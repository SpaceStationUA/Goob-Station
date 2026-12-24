// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Buckle.Components;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Pirate.Bitrunning;

public sealed class PirateNetpodSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateNetpodComponent, PreventCollideEvent>(OnPreventCollide);
    }

    // The pod is solid to passers-by. Its occupant must stay at the buckle offset inside its fixture.
    private void OnPreventCollide(Entity<PirateNetpodComponent> ent, ref PreventCollideEvent args)
    {
        if (TryComp<BuckleComponent>(args.OtherEntity, out var buckle) && buckle.BuckledTo == ent.Owner)
            args.Cancelled = true;
    }
}
