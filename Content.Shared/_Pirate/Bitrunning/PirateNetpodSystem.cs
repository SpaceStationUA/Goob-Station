// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Buckle.Components;
using Robust.Shared.Physics.Events;
using Robust.Shared.Physics.Systems;

namespace Content.Shared._Pirate.Bitrunning;

public sealed class PirateNetpodSystem : EntitySystem
{
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateNetpodComponent, StrappedEvent>(OnStrapped);
        SubscribeLocalEvent<PirateNetpodComponent, PreventCollideEvent>(OnPreventCollide);
    }

    // Reevaluate an existing contact if the player was pressed against the pod when they entered.
    private void OnStrapped(Entity<PirateNetpodComponent> ent, ref StrappedEvent args)
        => _physics.RegenerateContacts(args.Buckle.Owner);

    // The pod is solid to passers-by. Its occupant must stay at the buckle offset inside its fixture.
    private void OnPreventCollide(Entity<PirateNetpodComponent> ent, ref PreventCollideEvent args)
    {
        if (TryComp<BuckleComponent>(args.OtherEntity, out var buckle) && buckle.BuckledTo == ent.Owner)
            args.Cancelled = true;
    }
}
