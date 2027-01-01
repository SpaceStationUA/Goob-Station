// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Shared._Pirate.Poker;

namespace Content.Server._Pirate.Poker;

/// <summary>
/// Ranks are ordered first by multiplicity, then by value, so a four beats any
/// kicker in a pair of fours. Straights need only the top card (five for A2345).
/// </summary>
public static class PokerHands
{
    public static int Evaluate(PokerCard[] seven)
    {
        var best = 0;
        for (var i = 0; i < 6; i++)
        for (var j = i + 1; j < 7; j++)
        {
            var five = seven.Where((_, k) => k != i && k != j).ToArray();
            best = Math.Max(best, Score(five));
        }
        return best;
    }

    public static HandRank Rank(int score) => (HandRank) (score >> 20);

    private static int Score(PokerCard[] five)
    {
        var flush = five.All(c => c.Suit == five[0].Suit);
        var groups = five.GroupBy(c => (int) c.Rank)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key)
            .ToArray();

        var high = groups[0].Key;
        if (groups.Length == 5)
        {
            if (high == 14 && groups[1].Key == 5)
                high = 5;
            else if (high - groups[4].Key != 4)
                high = 0;

            if (high > 0)
            {
                var straight = !flush ? HandRank.Straight
                    : high == 14 ? HandRank.RoyalFlush : HandRank.StraightFlush;
                return ((int) straight << 20) | high;
            }
        }

        var rank = (groups[0].Count(), groups.Length) switch
        {
            (4, _) => HandRank.FourOfAKind,
            (3, 2) => HandRank.FullHouse,
            (3, _) => HandRank.ThreeOfAKind,
            (2, 3) => HandRank.TwoPair,
            (2, _) => HandRank.OnePair,
            _ => flush ? HandRank.Flush : HandRank.HighCard,
        };

        var score = (int) rank << 20;
        for (var i = 0; i < groups.Length; i++)
            score |= groups[i].Key << (16 - i * 4);
        return score;
    }

    /// <summary>
    /// Split the main pot and each side pot separately. A null score denotes a folded seat.
    /// Seats are in clockwise order starting immediately left of the dealer for odd chips.
    /// </summary>
    public static int[] SplitPot(int[] bets, int?[] scores)
    {
        var payouts = new int[bets.Length];
        var previous = 0;
        foreach (var level in bets.Where(b => b > 0).Distinct().OrderBy(b => b))
        {
            var contributors = Enumerable.Range(0, bets.Length).Where(i => bets[i] >= level).ToArray();
            var pot = (level - previous) * contributors.Length;
            previous = level;
            var best = contributors.Max(i => scores[i]);
            // If every contributor to this layer left, refund the unmatched excess.
            var winners = contributors.Where(i => scores[i] == best).ToArray();
            for (var i = 0; i < winners.Length; i++)
                payouts[winners[i]] += pot / winners.Length + (i < pot % winners.Length ? 1 : 0);
        }
        return payouts;
    }
}
