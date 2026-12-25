// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Shitmed.Body.Organ;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared.Body.Events;
using Content.Shared.Body.Organ;
using Content.Shared.Body.Systems;

namespace Content.Server._Pirate.Medical;

/// <summary>
/// Organ injuries belong to the organ. Surgery can only treat them on the part holding it.
/// </summary>
public sealed class OrganTraumaSystem : EntitySystem
{
    [Dependency] private readonly TraumaSystem _trauma = default!;
    [Dependency] private readonly WoundSystem _wounds = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<OrganComponent, OrganRemovedEvent>(OnRemoved);
        SubscribeLocalEvent<OrganComponent, OrganAddedEvent>(OnInserted);
        SubscribeLocalEvent<OrganDeathTraumaComponent, OrganAddedToBodyEvent>(OnAddedToBody, after: [typeof(BrainSystem)]);
    }

    private void OnRemoved(Entity<OrganComponent> organ, ref OrganRemovedEvent args)
    {
        if (TerminatingOrDeleted(args.OldPart)
            || !_trauma.TryGetWoundableTrauma(args.OldPart, out var injuries))
            return;

        var modifiers = organ.Comp.IntegrityModifiers;
        var detached = (TraumaSystem.OrganWoundDamage, organ.Owner);
        foreach (var injury in injuries)
        {
            if (injury.Comp.TraumaTarget != organ.Owner)
                continue;

            // Keep the damage on the organ while the old wound's trauma entity is deleted.
            if (modifiers.Remove((TraumaSystem.OrganWoundDamage, injury.Owner), out var damage))
                modifiers[detached] = modifiers.GetValueOrDefault(detached) + damage;

            _trauma.RemoveTrauma(injury);
        }
    }

    private void OnAddedToBody(Entity<OrganDeathTraumaComponent> death, ref OrganAddedToBodyEvent args)
    {
        if (!TryComp<OrganComponent>(death, out var organ)
            || organ.OrganSeverity != OrganSeverity.Destroyed
            || !TryComp<WoundableComponent>(args.Part, out var part))
            return;

        // Reattaching a whole head can preserve the original trauma without raising TraumaInducedEvent again.
        if (death.Comp.Trauma == TraumaSystem.Braindeath)
            EnsureComp<DebrainedComponent>(args.Body);

        _trauma.TryInflictOrganTrauma((args.Part, part), death, death.Comp.Trauma, organ.IntegrityCap);
    }

    private void OnInserted(Entity<OrganComponent> organ, ref OrganAddedEvent args)
    {
        if (organ.Comp.OrganIntegrity >= organ.Comp.IntegrityCap
            || organ.Comp.OrganSeverity == OrganSeverity.Destroyed
            || !TryComp<WoundableComponent>(args.Part, out var part))
            return;

        var modifiers = organ.Comp.IntegrityModifiers;
        if (!modifiers.TryGetValue((TraumaSystem.OrganWoundDamage, organ.Owner), out var damage)
            || !_wounds.TryInduceWound(args.Part, "Blunt", 0, out var wound, part))
            return;

        var inflicter = EnsureComp<TraumaInflicterComponent>(wound.Value.Owner);
        var injury = _trauma.AddTrauma(organ, (args.Part, part), (wound.Value.Owner, inflicter), TraumaSystem.OrganDamage, damage);
        if (injury == EntityUid.Invalid)
            return;

        modifiers.Remove((TraumaSystem.OrganWoundDamage, organ.Owner));
        modifiers[(TraumaSystem.OrganWoundDamage, injury)] = damage;
    }
}
