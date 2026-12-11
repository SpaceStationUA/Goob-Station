// SPDX-FileCopyrightText: Impstation contributors
// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: AGPL-3.0-only AND MIT

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.CrewMedal;

[Serializable, NetSerializable]
public enum CrewMedalUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class CrewMedalState(string reason, string? recipient) : BoundUserInterfaceState
{
    public const int MaxCharacters = 50;

    public readonly string Reason = reason;
    public readonly string? Recipient = recipient;
}

[Serializable, NetSerializable]
public sealed class CrewMedalReasonChangedMessage(string reason) : BoundUserInterfaceMessage
{
    public readonly string Reason = reason;
}
