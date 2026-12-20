namespace Racko.Core
{
    /// <summary>
    /// A computer player. It pictures where each number "belongs" (slot 0 for the lowest tenth of the deck, slot 9 for
    /// the highest), and swaps in cards that sit closer to their spot than what's there, keeping its rack in order.
    /// It only looks at what that player can see (its own rack, the held card, the top discard), so it never cheats.
    /// </summary>
    public static class Bot
    {
        /// <summary>The bot's move for player <paramref name="p"/> (call when it's their turn, or between rounds).</summary>
        public static Act Choose(Match m, int p)
        {
            if (m.Phase == Phase.RoundOver) return new Act(p, ActKind.NextRound);
            var rack = m.Racks[p];
            if (m.Phase == Phase.Draw)
            {
                if (m.Pile.Count > 0)
                {
                    var top = m.Pile[m.Pile.Count - 1];
                    int slot;
                    // a good fit on the pile: take it (else gamble on the deck)
                    if (BestGain(m, rack, top, out slot) >= Threshold(m)) return new Act(p, ActKind.TakeDiscard);
                }
                return m.Legal(new Act(p, ActKind.DrawDeck)) ? new Act(p, ActKind.DrawDeck) : new Act(p, ActKind.TakeDiscard);
            }
            // placing
            int best;
            var gain = BestGain(m, rack, m.Held, out best);
            if (gain > 0 || m.HeldFromPile) return new Act(p, ActKind.Place, best);
            return new Act(p, ActKind.Discard);
        }

        /// <summary>How much better a card has to make the rack before the bot takes it off the pile.</summary>
        private static int Threshold(Match m) { return m.Top * 2; } // about one slot's worth (see Badness)

        /// <summary>The best slot for <paramref name="card"/> and how much it improves the rack there (higher is better; 0 or less: no good anywhere).</summary>
        public static int BestGain(Match m, int[] rack, int card, out int slot)
        {
            slot = 0;
            var best = int.MinValue;
            var before = Badness(m, rack);
            for (var s = 0; s < rack.Length; s++)
            {
                var old = rack[s];
                rack[s] = card;
                var g = before - Badness(m, rack);
                rack[s] = old;
                if (g > best) { best = g; slot = s; }
            }
            return best;
        }

        /// <summary>
        /// How far a rack is from done (lower is better): each card's distance from its ideal spot, plus a big cost for
        /// every pair of neighbours in the wrong order, and a reward for the run in order from slot 0 (what scores).
        /// </summary>
        public static int Badness(Match m, int[] rack)
        {
            var n = rack.Length;
            var total = 0;
            for (var s = 0; s < n; s++)
            {
                // ideal value for slot s, scaled by 2n so it stays a whole number
                var ideal = (2 * s + 1) * m.Top;
                var d = rack[s] * 2 * n - ideal;
                total += d < 0 ? -d : d;
            }
            var step = m.Top * 2; // about one slot's worth
            for (var s = 1; s < n; s++) if (rack[s] < rack[s - 1]) total += step * 3;
            total -= Match.RunLength(rack) * step;
            return total;
        }
    }
}
