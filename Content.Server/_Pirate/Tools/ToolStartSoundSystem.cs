// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Tools;
using Content.Shared._Pirate.Tools;
using Content.Shared.Timing;
using Robust.Shared.Audio.Systems;

namespace Content.Server._Pirate.Tools;

public sealed partial class ToolStartSoundSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private UseDelaySystem _delay = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ToolStartSoundComponent, UseToolEvent>(OnUseTool);
    }

    private void OnUseTool(Entity<ToolStartSoundComponent> ent, ref UseToolEvent args)
    {
        // Tile use checks the delay; construction steps do not.
        if (TryComp<UseDelayComponent>(ent, out var delay) && _delay.IsDelayed((ent.Owner, delay)))
            return;

        // Construction steps are not predicted, so play the sound on the server for nearby users.
        _audio.PlayPvs(ent.Comp.Sound, ent);
    }
}
