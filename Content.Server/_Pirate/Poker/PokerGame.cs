// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Shared._Pirate.Poker;

namespace Content.Server._Pirate.Poker;

public sealed class PokerPlayer(EntityUid entity, string name, int stack)
{
    public readonly EntityUid Entity = entity;
    public readonly string Name = name;
    public int Stack = stack;
    public bool Left;
    public int CurrentBet;
    public int Committed;
    public int Payout;
    public int ActedAt = -1;
    public PokerPlayerStatus Status;
    public HandRank? Hand;
    public PokerCard[]? Cards;

    public void Commit(int amount)
    {
        var paid = Math.Min(amount, Stack);
        Stack -= paid;
        CurrentBet += paid;
        Committed += paid;
        if (Stack == 0)
            Status = PokerPlayerStatus.AllIn;
    }
}

/// <summary>One table. Seat order stays fixed until all pots have been settled.</summary>
public sealed class PokerGame
{
    public readonly List<PokerPlayer> Players = new();
    public readonly List<PokerCard> Board = new();
    public PokerRoundPhase Phase { get; private set; }
    public PokerPlayer? Current { get; private set; }
    public int Dealer { get; private set; } = -1;
    public int CurrentBet { get; private set; }
    public int MinRaise => CurrentBet + _lastRaise;
    public int Pot => Players.Sum(p => p.Committed);

    private List<PokerCard> _deck = new();
    private int _bigBlind;
    private int _lastRaise;

    public void Start(List<PokerCard> shuffled, int smallBlind, int bigBlind)
    {
        _deck = shuffled;
        _bigBlind = _lastRaise = CurrentBet = bigBlind;
        Phase = PokerRoundPhase.PreFlop;
        Dealer = Next(Dealer);
        foreach (var player in Players)
        {
            player.Status = PokerPlayerStatus.Active;
            player.ActedAt = -1;
            player.Cards = new[] { Deal(), Deal() };
        }

        // Heads-up the dealer posts the small blind and acts first preflop.
        var small = Players.Count == 2 ? Dealer : Next(Dealer);
        var big = Next(small);
        Players[small].Commit(smallBlind);
        Players[big].Commit(bigBlind);
        Advance(big);
    }

    private int Next(int index) => (index + 1) % Players.Count;

    private PokerCard Deal()
    {
        var card = _deck[^1];
        _deck.RemoveAt(_deck.Count - 1);
        return card;
    }

    public bool CanRaise(PokerPlayer player)
    {
        return player == Current && player.Stack + player.CurrentBet > CurrentBet &&
            (player.ActedAt < 0 || CurrentBet - player.ActedAt >= _lastRaise) &&
            Players.Any(p => p != player && p.Status == PokerPlayerStatus.Active);
    }

    public bool Act(PokerPlayer player, PokerAction action, int amount = 0)
    {
        if (player != Current)
            return false;

        switch (action)
        {
            case PokerAction.Fold:
                player.Status = PokerPlayerStatus.Folded;
                break;
            case PokerAction.Check when player.CurrentBet == CurrentBet:
                break;
            case PokerAction.Call when player.CurrentBet < CurrentBet:
                player.Commit(CurrentBet - player.CurrentBet);
                break;
            case PokerAction.Raise:
                var maximum = player.CurrentBet + player.Stack;
                if (!CanRaise(player) || amount <= CurrentBet || amount > maximum ||
                    amount < MinRaise && amount != maximum)
                    return false;

                // An incomplete all-in raises the price to call but doesn't reopen betting.
                _lastRaise = Math.Max(_lastRaise, amount - CurrentBet);
                CurrentBet = amount;
                player.Commit(amount - player.CurrentBet);
                break;
            default:
                return false;
        }

        player.ActedAt = CurrentBet;
        Advance(Players.IndexOf(player));
        return true;
    }

    public void Leave(PokerPlayer player)
    {
        if (Phase == PokerRoundPhase.Waiting)
        {
            RemoveSeat(player);
            return;
        }

        player.Left = true;
        // All-ins stay eligible, even if the player closes their window.
        if (player.Status != PokerPlayerStatus.Active || Current == null)
            return;

        player.Status = PokerPlayerStatus.Folded;
        // Leaving out of turn should not skip the player who is still thinking.
        Advance(Players.IndexOf(Current) - 1);
    }

    private void Advance(int after)
    {
        Current = null;
        if (Players.Count(p => p.Status != PokerPlayerStatus.Folded) == 1)
        {
            Finish(false);
            return;
        }

        var active = Players.Count(p => p.Status == PokerPlayerStatus.Active);
        if (active == 1)
        {
            // No further betting against all-in opponents. Only match their actual stakes.
            CurrentBet = Players.Where(p => p.Status != PokerPlayerStatus.Folded).Max(p => p.CurrentBet);
        }

        for (var i = 0; i < Players.Count; i++)
        {
            after = Next(after);
            var player = Players[after];
            if (player.Status == PokerPlayerStatus.Active &&
                (player.CurrentBet < CurrentBet || active > 1 && player.ActedAt < 0))
            {
                Current = player;
                return;
            }
        }

        if (active < 2 || Phase == PokerRoundPhase.River)
        {
            while (Board.Count < 5)
                Board.Add(Deal());
            Finish(true);
            return;
        }

        Phase++;
        do
        {
            Board.Add(Deal());
        } while (Board.Count < 3);

        CurrentBet = 0;
        _lastRaise = _bigBlind;
        foreach (var player in Players)
        {
            player.CurrentBet = 0;
            player.ActedAt = -1;
        }
        Advance(Dealer);
    }

    private void Finish(bool reveal)
    {
        Phase = PokerRoundPhase.Showdown;
        var seats = Players.Skip(Dealer + 1).Concat(Players.Take(Dealer + 1)).ToArray();
        var scores = new int?[seats.Length];
        for (var i = 0; i < seats.Length; i++)
        {
            var player = seats[i];
            if (player.Status == PokerPlayerStatus.Folded)
                continue;

            if (reveal)
            {
                var score = PokerHands.Evaluate(Board.Concat(player.Cards!).ToArray());
                scores[i] = score;
                player.Hand = PokerHands.Rank(score);
            }
            else
                scores[i] = 0;
        }

        var payouts = PokerHands.SplitPot(seats.Select(p => p.Committed).ToArray(), scores);
        for (var i = 0; i < seats.Length; i++)
        {
            var player = seats[i];
            player.Payout = payouts[i];
            player.Stack += payouts[i];
            player.Committed = 0;
            player.CurrentBet = 0;
            if (payouts[i] > 0 && player.Status != PokerPlayerStatus.Folded)
                player.Status = PokerPlayerStatus.Winner;
        }
    }

    public void Reset()
    {
        Phase = PokerRoundPhase.Waiting;
        Board.Clear();
        CurrentBet = 0;
        foreach (var player in Players.ToArray())
        {
            if (player.Left || player.Stack == 0)
            {
                RemoveSeat(player);
                continue;
            }

            player.Payout = 0;
            player.Hand = null;
            player.Cards = null;
            player.Status = PokerPlayerStatus.Waiting;
        }
    }

    private void RemoveSeat(PokerPlayer player)
    {
        if (Players.IndexOf(player) <= Dealer)
            Dealer--;
        Players.Remove(player);
    }
}
