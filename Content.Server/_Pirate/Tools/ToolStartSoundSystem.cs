// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Tools;
using Content.Shared._Pirate.Tools;
using Content.Shared.Timing;
using Content.Shared.Tools.Components;
using Robust.Shared.Audio.Systems;

namespace Content.Server._Pirate.Tools;

public sealed partial class ToolStartSoundSystem : EntitySystem
{
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private UseDelaySystem _delay = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ToolStartSoundComponent, ToolUseAttemptEvent>(OnUseAttempt);
        SubscribeLocalEvent<ToolStartSoundComponent, UseToolEvent>(OnUseTool);
    }

    // Tile use checks the delay before it starts; construction steps do not, so they wait here too.
    private void OnUseAttempt(EntityUid uid, ToolStartSoundComponent comp, ToolUseAttemptEvent args)
    {
        if (TryComp<UseDelayComponent>(uid, out var delay) && _delay.IsDelayed((uid, delay)))
            args.Cancel();
    }

    private void OnUseTool(Entity<ToolStartSoundComponent> ent, ref UseToolEvent args)
    {
        // Construction steps are not predicted, so play the sound on the server for nearby users.
        _audio.PlayPvs(ent.Comp.Sound, ent);
    }
}
