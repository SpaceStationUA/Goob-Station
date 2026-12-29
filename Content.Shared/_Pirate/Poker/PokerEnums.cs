// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Poker;

[Serializable, NetSerializable]
public enum CardSuit : byte
{
    Hearts,
    Diamonds,
    Clubs,
    Spades
}

[Serializable, NetSerializable]
public enum CardRank : byte
{
    Two = 2, Three, Four, Five, Six, Seven, Eight, Nine, Ten,
    Jack, Queen, King, Ace
}

[Serializable, NetSerializable]
public enum PokerRoundPhase : byte
{
    Waiting,
    PreFlop,
    Flop,
    Turn,
    River,
    Showdown
}

[Serializable, NetSerializable]
public enum PokerPlayerStatus : byte
{
    Waiting,
    Active,
    Folded,
    AllIn,
    Winner
}

[Serializable, NetSerializable]
public enum HandRank : byte
{
    HighCard,
    OnePair,
    TwoPair,
    ThreeOfAKind,
    Straight,
    Flush,
    FullHouse,
    FourOfAKind,
    StraightFlush,
    RoyalFlush
}

[Serializable, NetSerializable]
public enum PokerUiKey : byte
{
    Key
}

[Serializable, NetSerializable]
public enum PokerAction : byte
{
    Request,
    Join,
    Leave,
    Start,
    Fold,
    Check,
    Call,
    Raise,
}

[Serializable, NetSerializable]
public readonly record struct PokerCard(CardSuit Suit, CardRank Rank);
