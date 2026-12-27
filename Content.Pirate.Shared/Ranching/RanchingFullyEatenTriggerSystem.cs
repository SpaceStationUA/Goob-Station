// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Nutrition;
using Content.Shared.StatusEffectNew;
using Content.Shared.Trigger.Systems;

namespace Content.Pirate.Shared.Ranching;

public sealed class RanchingFullyEatenTriggerSystem : EntitySystem
{
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly TriggerSystem _trigger = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RanchingTriggerOnFullyEatenComponent, FullyEatenEvent>(OnFullyEaten);
    }

    private void OnFullyEaten(Entity<RanchingTriggerOnFullyEatenComponent> ent, ref FullyEatenEvent args)
    {
        // ModifyStatusEffect cannot be sent inside a networked EntityEffectOnTrigger.
        if (ent.Comp.StatusEffect is { } effect)
            _status.TryAddStatusEffectDuration(args.User, effect, ent.Comp.Duration);

        _trigger.Trigger(ent.Owner, args.User, TriggerSystem.DefaultTriggerKey);
    }
}
