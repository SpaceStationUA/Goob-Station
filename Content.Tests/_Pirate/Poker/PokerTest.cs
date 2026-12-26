// SPDX-FileCopyrightText: 2026 Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using System;
using System.Linq;
using Content.Server._Pirate.Poker;
using Content.Shared._Pirate.Poker;
using NUnit.Framework;
using Robust.Shared.GameObjects;

namespace Content.Tests._Pirate.Poker;

[TestFixture]
public sealed class PokerTest
{
    private static int Score(string hand)
    {
        var cards = hand.Split(' ').Select(c => new PokerCard(
            (CardSuit) "hdcs".IndexOf(c[1]),
            (CardRank) ("23456789TJQKA".IndexOf(c[0]) + 2))).ToArray();
        return PokerHands.Evaluate(cards);
    }

    [TestCase("As Kh Jd 9s 7h 5d 2c", HandRank.HighCard)]
    [TestCase("As Ah Jd 9s 7h 5d 2c", HandRank.OnePair)]
    [TestCase("As Ah Jd Js 7h 5d 2c", HandRank.TwoPair)]
    [TestCase("As Ah Ad Js 7h 5d 2c", HandRank.ThreeOfAKind)]
    [TestCase("As 2h 3d 4s 5h 9d Jc", HandRank.Straight)]
    [TestCase("As 2s Ks 4s 5s 9d Jc", HandRank.Flush)]
    [TestCase("As Ah Ad Js Jh Jd 2c", HandRank.FullHouse)]
    [TestCase("As Ah Ad Ac Jh Jd 2c", HandRank.FourOfAKind)]
    [TestCase("As 2s 3s 4s 5s 9d Jc", HandRank.StraightFlush)]
    [TestCase("Ts Js Qs Ks As 9d Jc", HandRank.RoyalFlush)]
    public void BestFiveOfSeven(string hand, HandRank expected)
        => Assert.That(PokerHands.Rank(Score(hand)), Is.EqualTo(expected));

    [TestCase("6h 2c 3d 4s 5s 9d Jc", "As 2c 3d 4s 5s 9d Jc")]
    [TestCase("3s 3c 4d 6h 8s 9d Jc", "2s 2c Ad Kh Qs 9d Jc")]
    [TestCase("As Ah 3d 3h 8s 9d Jc", "Ks Kc Qd Qh As 9d Jc")]
    [TestCase("As Ah 2d 2h 2s 9d Ac", "Ks Kc Kd Qh Qs 9d Jc")]
    [TestCase("Qs Qh Ad 7h 9s 6d 3c", "Qs Qh Ad 7h 8s 6d 3c")]
    public void Tiebreakers(string stronger, string weaker)
        => Assert.That(Score(stronger), Is.GreaterThan(Score(weaker)));

    [Test]
    public void BoardPlaysAndOddChipGoesLeftOfButton()
    {
        var first = Score("Ah Kh Qh Jh Th 2c 3s");
        var second = Score("Ah Kh Qh Jh Th Ad Ac");
        Assert.That(first, Is.EqualTo(second));
        Assert.That(PokerHands.SplitPot([51, 51, 51], [first, null, second]), Is.EqualTo(new[] { 77, 0, 76 }));
    }

    [Test]
    public void AllInCanWinMainPotButNotSidePots()
    {
        // 400 main, 300 split side, 100 unmatched. Folded chips still count.
        var wins = PokerHands.SplitPot([100, 200, 300, 200], [9, 6, 6, null]);
        Assert.That(wins, Is.EqualTo(new[] { 400, 150, 250, 0 }));
    }

    private static PokerGame Deal(params int[] stacks)
    {
        var game = new PokerGame();
        for (var i = 0; i < stacks.Length; i++)
            game.Players.Add(new PokerPlayer(new EntityUid(i + 1), $"Seat {i}", stacks[i]));
        var deck = (from suit in Enum.GetValues<CardSuit>()
                    from rank in Enum.GetValues<CardRank>()
                    select new PokerCard(suit, rank)).ToList();
        game.Start(deck, 50, 100);
        return game;
    }

    [Test]
    public void HeadsUpOrderBlindsAndOutOfTurnRequests()
    {
        var game = Deal(2000, 2000);
        var dealer = game.Players[0];
        var other = game.Players[1];
        Assert.That(game.Current, Is.SameAs(dealer));
        Assert.That(game.Act(other, PokerAction.Fold), Is.False);
        Assert.That(game.Act(dealer, PokerAction.Check), Is.False);
        Assert.That(game.Act(dealer, PokerAction.Raise, int.MaxValue), Is.False);
        Assert.That(game.Act(dealer, PokerAction.Raise, 199), Is.False);
        Assert.That(game.Pot, Is.EqualTo(150));
        Assert.That(game.Act(dealer, PokerAction.Call), Is.True);
        Assert.That(game.Act(other, PokerAction.Check), Is.True);
        Assert.That(game.Phase, Is.EqualTo(PokerRoundPhase.Flop));
        Assert.That(game.Current, Is.SameAs(other));
        Assert.That(game.Act(other, PokerAction.Raise, 200), Is.True);
        Assert.That(game.Act(dealer, PokerAction.Fold), Is.True);
        Assert.That(other.Stack, Is.EqualTo(2100));
        Assert.That(dealer.Stack, Is.EqualTo(1900));
        Assert.That(game.Pot, Is.Zero);
    }

    [Test]
    public void ShortRaiseDoesNotReopenBettingAndAllInRunsOutBoard()
    {
        var game = Deal(1000, 140, 1000);
        var a = game.Players[0];
        var b = game.Players[1];
        var c = game.Players[2];
        Assert.That(game.Act(a, PokerAction.Call), Is.True);
        Assert.That(game.Act(b, PokerAction.Raise, 140), Is.True);
        Assert.That(game.Act(c, PokerAction.Call), Is.True);
        Assert.That(game.Act(a, PokerAction.Raise, 240), Is.False);
        Assert.That(game.Act(a, PokerAction.Call), Is.True);
        Assert.That(game.Current, Is.SameAs(c));
        game.Leave(b);
        Assert.That(b.Status, Is.EqualTo(PokerPlayerStatus.AllIn));
        Assert.That(game.Act(c, PokerAction.Raise, 860), Is.True);
        Assert.That(game.Act(a, PokerAction.Call), Is.True);
        Assert.That(game.Phase, Is.EqualTo(PokerRoundPhase.Showdown));
        Assert.That(game.Board, Has.Count.EqualTo(5));
        Assert.That(game.Players.Sum(p => p.Stack), Is.EqualTo(2140));
    }

    [Test]
    public void LeavingRaiserCannotForceACallAgainstAnAllIn()
    {
        var game = Deal(100, 1000, 1000);
        var allIn = game.Players[0];
        var raiser = game.Players[1];
        var remaining = game.Players[2];
        Assert.That(game.Act(allIn, PokerAction.Call), Is.True);
        Assert.That(game.Act(raiser, PokerAction.Call), Is.True);
        Assert.That(game.Act(remaining, PokerAction.Check), Is.True);
        Assert.That(game.Act(raiser, PokerAction.Raise, 500), Is.True);
        Assert.That(game.Current, Is.SameAs(remaining));

        game.Leave(raiser);

        Assert.That(game.Phase, Is.EqualTo(PokerRoundPhase.Showdown));
        Assert.That(game.Current, Is.Null);
        Assert.That(remaining.Hand, Is.Not.Null);
        Assert.That(raiser.Stack, Is.EqualTo(900)); // Only the unmatched 500 is refunded.
        Assert.That(allIn.Payout + remaining.Payout, Is.EqualTo(300));
        Assert.That(game.Players.Sum(p => p.Stack), Is.EqualTo(2100));
    }

    [Test]
    public void ShortBlindsAndLeavingOutOfTurnPreserveBank()
    {
        var game = Deal(100, 30);
        Assert.That(game.Phase, Is.EqualTo(PokerRoundPhase.Showdown));
        Assert.That(game.Players.Sum(p => p.Stack), Is.EqualTo(130));

        game = Deal(900, 600, 500);
        game.Leave(game.Players[1]);
        Assert.That(game.Current, Is.SameAs(game.Players[0]));
        game.Leave(game.Players[0]);
        Assert.That(game.Players[2].Stack, Is.EqualTo(550));
        Assert.That(game.Players.Sum(p => p.Stack), Is.EqualTo(2000));
    }
}
