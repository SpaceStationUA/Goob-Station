// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server.GameTicking.Presets;

public sealed partial class GamePresetPrototype
{
    [DataField]
    public TimeSpan VotedLobbyExtension { get; private set; }

    [DataField]
    public LocId? VotedMessage { get; private set; }
}
