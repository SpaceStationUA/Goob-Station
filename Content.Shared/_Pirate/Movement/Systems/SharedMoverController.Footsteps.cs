// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Movement.Components;
using Content.Shared.Movement.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;

namespace Content.Shared.Movement.Systems;

public abstract partial class SharedMoverController
{
    public AudioParams GetFootstepAudioParams(Entity<MobMoverComponent> mover, SoundSpecifier sound, bool sprinting)
    {
        var modifier = sprinting ? InputMoverComponent.SprintingSoundModifier : InputMoverComponent.WalkingSoundModifier;
        if (TryComp<LightStepComponent>(mover, out var lightStep))
            modifier += SharedAudioSystem.GainToVolume(lightStep.Gain);

        return sound.Params.AddVolume(modifier)
            .WithVariation(sound.Params.Variation ?? mover.Comp.FootstepVariation);
    }
}
