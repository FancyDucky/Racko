using System;
using System.Collections.Generic;

namespace Racko.Core
{
    /// <summary>Where a match is: waiting for the player whose turn it is to draw, to place what they drew, or between rounds.</summary>
    public enum Phase : byte { Draw, Place, RoundOver, GameOver }

    public enum ActKind : byte
    {
        /// <summary>Take the top card of the face-down deck.</summary>
        DrawDeck = 1,
        /// <summary>Take the top card of the face-up discard pile (it must then go into the rack).</summary>
        TakeDiscard = 2,
        /// <summary>Put the held card into rack slot <see cref="Act.Slot"/>; the card that was there goes on the discard pile.</summary>
        Place = 3,
        /// <summary>Throw the held card away (only a card drawn from the deck).</summary>
        Discard = 4,
        /// <summary>Deal the next round (between rounds).</summary>
        NextRound = 5,
    }

    /// <summary>One thing a player does. Everything that happens in a match is a list of these.</summary>
    public struct Act
    {
        public byte Player;
        public ActKind Kind;
        public byte Slot;

        public Act(int player, ActKind kind, int slot = 0) { Player = (byte)player; Kind = kind; Slot = (byte)slot; }
        public override string ToString() { return "P" + Player + " " + Kind + (Kind == ActKind.Place ? " " + Slot : ""); }
    }

    /// <summary>What an act did, for the table to animate (the cards are known by their numbers: each is unique).</summary>
    public struct Move
    {
        public Act Act;
        /// <summary>The card that moved (drawn, taken, placed or thrown away).</summary>
        public int Card;
        /// <summary>Place: the card pushed out of the rack onto the discard pile.</summary>
        public int Bumped;
        /// <summary>The deck ran out and the discard pile was shuffled back in to make a new one.</summary>
        public bool Reshuffled;
        /// <summary>This act finished the round (someone's rack is in order).</summary>
        public bool RoundWon;
    }

    /// <summary>
    /// The rules. Every player has a rack of ten slots filled with numbered cards (1 to 40 for two players, 50 for
    /// three, 60 for four, every number once). On your turn take the top card of the deck or of the discard pile, then
    /// swap it into any slot of your rack (the old card is discarded) or, if it came from the deck, throw it away.
    /// The first to have all ten in order, lowest in slot 0 to highest in slot 9, wins the round. Each round scores
    /// 5 points per card in order from slot 0 (the winner gets all ten plus a bonus); first to 500 wins.
    ///
    /// Deterministic: no floats, no clock, no System.Random, no hash ordering. Every PC that starts from the same seed
    /// and applies the same acts ends up with exactly the same match, which is how online play stays in step.
    /// </summary>
    public sealed class Match
    {
        public const int Slots = 10, MinPlayers = 2, MaxPlayers = 4;
        public const int PointsPerCard = 5, WinBonus = 25, Target = 500;

        public readonly int Players;
        public readonly int[][] Racks;
        /// <summary>Face-down deck, top card last.</summary>
        public readonly List<int> Deck = new List<int>();
        /// <summary>Face-up discard pile, top card last.</summary>
        public readonly List<int> Pile = new List<int>();
        public readonly int[] Scores;
        /// <summary>What each player scored last round (shown between rounds).</summary>
        public readonly int[] LastRound;

        public Phase Phase { get; private set; }
        public int Turn { get; private set; }
        public int Round { get; private set; }
        public int Dealer { get; private set; }
        /// <summary>The card the player whose turn it is has in hand (0: none).</summary>
        public int Held { get; private set; }
        /// <summary>The held card came from the discard pile (so everyone has seen it, and it can't be thrown back).</summary>
        public bool HeldFromPile { get; private set; }
        /// <summary>Who won the last round (-1 while it's on), and who won the match (-1 until it's over).</summary>
        public int RoundWinner { get; private set; }
        public int Champion { get; private set; }
        /// <summary>How many turns have been played this round (a round that goes on for ever ends at <see cref="MaxTurns"/>).</summary>
        public int TurnsThisRound { get; private set; }
        public const int MaxTurns = 600;

        private readonly Rng _rng;

        /// <summary>The highest card number in this match.</summary>
        public int Top { get { return 20 + 10 * Players; } }

        public Match(int players, ulong seed)
        {
            if (players < MinPlayers || players > MaxPlayers) throw new ArgumentOutOfRangeException("players");
            Players = players;
            Racks = new int[players][];
            for (var p = 0; p < players; p++) Racks[p] = new int[Slots];
            Scores = new int[players];
            LastRound = new int[players];
            _rng = new Rng(seed);
            Champion = -1;
            Dealer = (int)_rng.Next((uint)players);
            Deal();
        }

        private void Deal()
        {
            Deck.Clear();
            Pile.Clear();
            for (var c = 1; c <= Top; c++) Deck.Add(c);
            Shuffle(Deck);
            // one card at a time round the table, filling each rack from its last slot to its first
            for (var s = Slots - 1; s >= 0; s--)
                for (var k = 1; k <= Players; k++)
                    Racks[(Dealer + k) % Players][s] = Pop(Deck);
            Pile.Add(Pop(Deck));
            Turn = (Dealer + 1) % Players;
            Phase = Phase.Draw;
            Held = 0;
            HeldFromPile = false;
            RoundWinner = -1;
            TurnsThisRound = 0;
            Round++;
        }

        private void Shuffle(List<int> cards)
        {
            for (var k = cards.Count - 1; k > 0; k--)
            {
                var j = (int)_rng.Next((uint)(k + 1));
                var t = cards[k]; cards[k] = cards[j]; cards[j] = t;
            }
        }

        private static int Pop(List<int> cards)
        {
            var c = cards[cards.Count - 1];
            cards.RemoveAt(cards.Count - 1);
            return c;
        }

        /// <summary>Can this be done right now?</summary>
        public bool Legal(Act a)
        {
            if (a.Kind == ActKind.NextRound) return Phase == Phase.RoundOver && a.Player < Players;
            if (a.Player != Turn) return false;
            switch (a.Kind)
            {
                case ActKind.DrawDeck: return Phase == Phase.Draw && (Deck.Count > 0 || Pile.Count > 1);
                case ActKind.TakeDiscard: return Phase == Phase.Draw && Pile.Count > 0;
                case ActKind.Place: return Phase == Phase.Place && a.Slot < Slots;
                case ActKind.Discard: return Phase == Phase.Place && !HeldFromPile;
                default: return false;
            }
        }

        /// <summary>Does it (check <see cref="Legal"/> first: an illegal act throws).</summary>
        public Move Apply(Act a)
        {
            if (!Legal(a)) throw new InvalidOperationException("Not allowed now: " + a + " (" + Phase + ", turn " + Turn + ")");
            var m = new Move { Act = a };
            switch (a.Kind)
            {
                case ActKind.DrawDeck:
                    if (Deck.Count == 0)
                    {
                        // the deck ran out: everything but the top discard is shuffled into a new deck
                        var top = Pop(Pile);
                        Deck.AddRange(Pile);
                        Pile.Clear();
                        Pile.Add(top);
                        Shuffle(Deck);
                        m.Reshuffled = true;
                    }
                    Held = Pop(Deck);
                    HeldFromPile = false;
                    Phase = Phase.Place;
                    m.Card = Held;
                    break;
                case ActKind.TakeDiscard:
                    Held = Pop(Pile);
                    HeldFromPile = true;
                    Phase = Phase.Place;
                    m.Card = Held;
                    break;
                case ActKind.Place:
                {
                    var rack = Racks[a.Player];
                    m.Card = Held;
                    m.Bumped = rack[a.Slot];
                    rack[a.Slot] = Held;
                    Pile.Add(m.Bumped);
                    Held = 0;
                    if (InOrder(rack)) { EndRound(a.Player); m.RoundWon = true; }
                    else NextTurn();
                    break;
                }
                case ActKind.Discard:
                    m.Card = Held;
                    Pile.Add(Held);
                    Held = 0;
                    NextTurn();
                    break;
                case ActKind.NextRound:
                    Dealer = (Dealer + 1) % Players;
                    Deal();
                    break;
            }
            return m;
        }

        private void NextTurn()
        {
            HeldFromPile = false;
            Turn = (Turn + 1) % Players;
            Phase = Phase.Draw;
            TurnsThisRound++;
            // nobody can finish (it can happen with bots in theory): the round ends with nobody winning it
            if (TurnsThisRound >= MaxTurns) EndRound(-1);
        }

        private void EndRound(int winner)
        {
            RoundWinner = winner;
            HeldFromPile = false;
            for (var p = 0; p < Players; p++)
            {
                LastRound[p] = p == winner ? Slots * PointsPerCard + WinBonus : RunLength(Racks[p]) * PointsPerCard;
                Scores[p] += LastRound[p];
            }
            var best = -1;
            for (var p = 0; p < Players; p++)
                if (Scores[p] >= Target && (best < 0 || Scores[p] > Scores[best] || (Scores[p] == Scores[best] && p == winner))) best = p;
            Champion = best;
            Phase = best >= 0 ? Phase.GameOver : Phase.RoundOver;
        }

        /// <summary>All ten from lowest to highest?</summary>
        public static bool InOrder(int[] rack)
        {
            for (var s = 1; s < rack.Length; s++) if (rack[s] < rack[s - 1]) return false;
            return true;
        }

        /// <summary>How many cards from slot 0 are in order (what a round scores).</summary>
        public static int RunLength(int[] rack)
        {
            var n = 1;
            while (n < rack.Length && rack[n] > rack[n - 1]) n++;
            return n;
        }

        /// <summary>A fingerprint of the whole match, to check two PCs agree.</summary>
        public uint Checksum()
        {
            uint h = 2166136261;
            Action<int> mix = v => { unchecked { h = (h ^ (uint)v) * 16777619; } };
            mix(Players); mix((int)Phase); mix(Turn); mix(Round); mix(Dealer); mix(Held); mix(HeldFromPile ? 1 : 0);
            foreach (var r in Racks) foreach (var c in r) mix(c);
            mix(Deck.Count); foreach (var c in Deck) mix(c);
            mix(Pile.Count); foreach (var c in Pile) mix(c);
            foreach (var s in Scores) mix(s);
            mix((int)_rng.State); mix((int)(_rng.State >> 32));
            return h;
        }
    }

    /// <summary>A small deterministic random number generator (xorshift64*), the same on every PC.</summary>
    public sealed class Rng
    {
        public ulong State { get; private set; }

        public Rng(ulong seed) { State = seed == 0 ? 0x9E3779B97F4A7C15UL : seed; }

        public ulong NextU64()
        {
            var x = State;
            x ^= x >> 12; x ^= x << 25; x ^= x >> 27;
            State = x;
            return x * 2685821657736338717UL;
        }

        /// <summary>0 to max-1, without bias.</summary>
        public uint Next(uint max)
        {
            if (max <= 1) return 0;
            var limit = ulong.MaxValue - ulong.MaxValue % max;
            ulong v;
            do v = NextU64(); while (v >= limit);
            return (uint)(v % max);
        }
    }
}
