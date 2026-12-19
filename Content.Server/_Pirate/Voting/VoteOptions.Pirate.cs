// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking.Presets;
using Robust.Shared.Prototypes;

namespace Content.Server.Voting;

public sealed partial class VoteOptions
{
    public Dictionary<object, VoteOptionVisuals> OptionVisuals { get; } = new();
}

public readonly record struct VoteOptionVisuals(string? Icon, EntProtoId? Preview, string? Hint = null)
{
    public static VoteOptionVisuals ForPreset(GamePresetPrototype preset)
    {
        if (preset.ArenaFallbackMap == null || string.IsNullOrWhiteSpace(preset.Description))
            return default;

        var text = Loc.GetString(preset.Description);
        var players = (preset.MinPlayers, preset.MaxPlayers) switch
        {
            ({ } min, { } max) => Loc.GetString("pirate-vote-player-range", ("min", min), ("max", max)),
            ({ } min, null) => Loc.GetString("pirate-vote-player-min", ("min", min)),
            (null, { } max) => Loc.GetString("pirate-vote-player-max", ("max", max)),
            _ => null,
        };
        return new(null, null, players == null ? text : $"{text}\n{players}");
    }
}
