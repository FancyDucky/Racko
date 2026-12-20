using System.Collections.Generic;
using NUnit.Framework;
using Racko.Core;
using Racko.Core.Net;

namespace Racko.Tests
{
    public class RuleTests
    {
        [TestCase(2, 40)]
        [TestCase(3, 50)]
        [TestCase(4, 60)]
        public void DealUsesEveryCardOnce(int players, int top)
        {
            var m = new Match(players, 7);
            Assert.AreEqual(top, m.Top);
            var seen = new HashSet<int>();
            foreach (var r in m.Racks) foreach (var c in r) Assert.IsTrue(seen.Add(c));
            foreach (var c in m.Deck) Assert.IsTrue(seen.Add(c));
            foreach (var c in m.Pile) Assert.IsTrue(seen.Add(c));
            Assert.AreEqual(top, seen.Count);
            Assert.AreEqual(1, m.Pile.Count);
            Assert.AreEqual(Phase.Draw, m.Phase);
        }

        [Test]
        public void SameSeedSameDeal()
        {
            Assert.AreEqual(new Match(3, 99).Checksum(), new Match(3, 99).Checksum());
            Assert.AreNotEqual(new Match(3, 99).Checksum(), new Match(3, 100).Checksum());
        }

        [Test]
        public void OnlyThePlayerWhoseTurnItIsMoves()
        {
            var m = new Match(2, 1);
            var other = (m.Turn + 1) % 2;
            Assert.IsFalse(m.Legal(new Act(other, ActKind.DrawDeck)));
            Assert.IsTrue(m.Legal(new Act(m.Turn, ActKind.DrawDeck)));
            Assert.IsFalse(m.Legal(new Act(m.Turn, ActKind.Place, 3)), "can't place before drawing");
        }

        [Test]
        public void SwapPutsOldCardOnPile()
        {
            var m = new Match(2, 5);
            var p = m.Turn;
            var top = m.Pile[m.Pile.Count - 1];
            m.Apply(new Act(p, ActKind.TakeDiscard));
            Assert.IsFalse(m.Legal(new Act(p, ActKind.Discard)), "a card from the pile must go in the rack");
            var old = m.Racks[p][4];
            var mv = m.Apply(new Act(p, ActKind.Place, 4));
            Assert.AreEqual(top, m.Racks[p][4]);
            Assert.AreEqual(old, m.Pile[m.Pile.Count - 1]);
            Assert.AreEqual(old, mv.Bumped);
            Assert.AreEqual((p + 1) % 2, m.Turn);
        }

        [Test]
        public void DrawnCardCanBeThrownAway()
        {
            var m = new Match(2, 5);
            var p = m.Turn;
            var mv = m.Apply(new Act(p, ActKind.DrawDeck));
            m.Apply(new Act(p, ActKind.Discard));
            Assert.AreEqual(mv.Card, m.Pile[m.Pile.Count - 1]);
        }

        [Test]
        public void ScoringCountsRunFromSlotZero()
        {
            Assert.AreEqual(3, Match.RunLength(new[] { 2, 5, 9, 1, 20, 21, 22, 23, 24, 25 }));
            Assert.AreEqual(10, Match.RunLength(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }));
            Assert.AreEqual(1, Match.RunLength(new[] { 9, 5, 6, 7, 8, 10, 11, 12, 13, 14 }));
            Assert.IsTrue(Match.InOrder(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 }));
            Assert.IsFalse(Match.InOrder(new[] { 1, 2, 3, 4, 5, 6, 7, 8, 10, 9 }));
        }

        [Test]
        public void DeckRunsOutAndIsReshuffled()
        {
            var m = new Match(2, 3);
            var reshuffled = false;
            for (var k = 0; k < 400 && m.Phase != Phase.RoundOver && m.Phase != Phase.GameOver; k++)
            {
                var mv = m.Apply(new Act(m.Turn, ActKind.DrawDeck));
                reshuffled |= mv.Reshuffled;
                m.Apply(new Act(m.Turn, ActKind.Discard)); // never improves: the deck must cycle
                Assert.AreEqual(m.Top, Count(m));
            }
            Assert.IsTrue(reshuffled);
        }

        private static int Count(Match m)
        {
            var n = m.Deck.Count + m.Pile.Count + (m.Held != 0 ? 1 : 0);
            foreach (var r in m.Racks) n += r.Length;
            return n;
        }

        [TestCase(2)]
        [TestCase(3)]
        [TestCase(4)]
        public void BotsFinishWholeGames(int players)
        {
            var rounds = 0;
            for (ulong seed = 1; seed <= 20; seed++)
            {
                var m = new Match(players, seed);
                var steps = 0;
                while (m.Phase != Phase.GameOver)
                {
                    var a = Bot.Choose(m, m.Phase == Phase.RoundOver ? 0 : m.Turn);
                    Assert.IsTrue(m.Legal(a), a + " in " + m.Phase);
                    m.Apply(a);
                    if (a.Kind == ActKind.NextRound) rounds++;
                    Assert.Less(++steps, 100000, "game never ended");
                    Assert.AreEqual(m.Top, Count(m));
                }
                Assert.GreaterOrEqual(m.Scores[m.Champion], Match.Target);
            }
            Assert.Greater(rounds, 0);
        }

        [Test]
        public void BotsUsuallyWinRoundsInsteadOfStalling()
        {
            var won = 0;
            for (ulong seed = 1; seed <= 50; seed++)
            {
                var m = new Match(2, seed);
                while (m.Phase == Phase.Draw || m.Phase == Phase.Place) m.Apply(Bot.Choose(m, m.Turn));
                if (m.RoundWinner >= 0) won++;
            }
            Assert.GreaterOrEqual(won, 48, "bots should finish nearly every round");
        }
    }

    public class NetTests
    {
        [Test]
        public void HostAndPlayersStayInStep()
        {
            var hub = new Loopback();
            var host = Session.Host(hub.Host(), "Host");
            var a = Session.Join(hub.Join(), "Ann");
            var b = Session.Join(hub.Join(), "Bob");
            Pump(host, a, b);
            Assert.AreEqual(1, a.Me);
            Assert.AreEqual(2, b.Me);
            host.AddBot();
            Pump(host, a, b);
            Assert.AreEqual(SeatKind.Bot, a.Seats[3].Kind);

            host.Begin(12345);
            Pump(host, a, b);
            Assert.IsTrue(a.Playing && b.Playing);
            var all = new[] { host, a, b };
            var guard = 0;
            while (host.Match.Phase != Phase.GameOver)
            {
                var m = host.Match;
                if (m.Phase == Phase.RoundOver) host.Do(new Act(host.Me, ActKind.NextRound));
                else
                {
                    // whoever's turn it is moves on their own PC
                    var turn = m.Turn;
                    var who = host.IsBot(turn) ? host : all[turn];
                    who.Do(Bot.Choose(who.Match, turn));
                }
                Pump(host, a, b);
                Assert.Less(++guard, 200000);
                Assert.IsNull(a.Problem, a.Problem);
                Assert.IsNull(b.Problem, b.Problem);
                Assert.AreEqual(host.Match.Checksum(), a.Match.Checksum());
                Assert.AreEqual(host.Match.Checksum(), b.Match.Checksum());
            }
        }

        [Test]
        public void PlayerCantMoveForSomeoneElse()
        {
            var hub = new Loopback();
            var host = Session.Host(hub.Host(), "Host");
            var a = Session.Join(hub.Join(), "Ann");
            Pump(host, a);
            host.Begin(1);
            Pump(host, a);
            var other = 1 - a.Me;
            // forge a message straight to the host for the other seat
            var before = host.Applied;
            if (host.Match.Turn == other)
            {
                var t = typeof(Session).GetField("_t", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                ((ITransport)t.GetValue(a)).Send(0, new Writer(Msg.Act).U8(other).U8((int)ActKind.DrawDeck).U8(0).Done());
                Pump(host, a);
            }
            Assert.AreEqual(before, host.Applied);
        }

        [Test]
        public void WrongVersionIsRefused()
        {
            var hub = new Loopback();
            var host = Session.Host(hub.Host(), "Host");
            var t = hub.Join();
            t.Send(0, new Writer(Msg.Hello).U16(Session.Version + 1).Str("Old").U64(0).Done());
            host.Tick();
            int peer; byte[] data;
            Assert.IsTrue(t.Receive(out peer, out data));
            Assert.AreEqual(Msg.Refuse, new Reader(data).Kind);
            Assert.AreEqual(1, host.Occupied);
        }

        [Test]
        public void PlayerWhoLeavesBecomesBot()
        {
            var hub = new Loopback();
            var host = Session.Host(hub.Host(), "Host");
            var ta = hub.Join();
            var a = Session.Join(ta, "Ann");
            Pump(host, a);
            host.Begin(4);
            Pump(host, a);
            ta.Close();
            host.Tick();
            Assert.IsTrue(host.IsBot(1));
        }

        private static void Pump(params Session[] s)
        {
            for (var k = 0; k < 4; k++) foreach (var x in s) x.Tick();
        }
    }
}
