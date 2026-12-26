// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Poker;

[Serializable, NetSerializable]
public sealed class PokerActionMessage(PokerAction action, uint revision, int amount = 0) : BoundUserInterfaceMessage
{
    public PokerAction Action = action;
    public uint Revision = revision;
    public int Amount = amount;
}

[Serializable, NetSerializable]
public sealed class PokerPlayerState
{
    public string PlayerName = string.Empty;
    public int Stack;
    public int CurrentBet;
    public int Payout;
    public PokerPlayerStatus Status;
    public HandRank? Hand;
    public PokerCard[]? HoleCards;
    public bool IsCurrentTurn;
    public bool IsDealer;
}

// Pirate: this is sent to just one viewer. A shared BUI state would expose opponents' cards.
[Serializable, NetSerializable]
public sealed class PokerTableMessage : BoundUserInterfaceMessage
{
    public uint Revision;
    public PokerPlayerState[] Players = Array.Empty<PokerPlayerState>();
    public PokerCard[] CommunityCards = Array.Empty<PokerCard>();
    public PokerRoundPhase Phase;
    public int MySeatIndex;
    public int Pot;
    public int CurrentBet;
    public int MinRaise;
    public int SmallBlind;
    public int BigBlind;
    public int BuyIn;
    public bool CanJoin;
    public bool CanStart;
    public bool CanRaise;
}
