// SPDX-FileCopyrightText: 2026 SpaceStationUA
// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Administration.MentorHelp;

[Serializable, NetSerializable]
public sealed class MentorHelpDiscordRelayUpdated : EntityEventArgs
{
    public bool Enabled { get; }

    public MentorHelpDiscordRelayUpdated(bool enabled)
    {
        Enabled = enabled;
    }
}
