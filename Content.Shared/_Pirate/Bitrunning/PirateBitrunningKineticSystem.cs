// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Humanoid;
using Robust.Shared.GameStates;
using Robust.Shared.Physics.Events;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunningHumanPassthroughComponent : Component;

public sealed class PirateBitrunningKineticSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningHumanPassthroughComponent, PreventCollideEvent>(OnCollide);
    }

    private void OnCollide(Entity<PirateBitrunningHumanPassthroughComponent> ent, ref PreventCollideEvent args)
    {
        // Nova's carbon/human includes humanoid species. Skip both impact and lag compensation fixtures.
        if (HasComp<HumanoidAppearanceComponent>(args.OtherEntity))
            args.Cancelled = true;
    }
}
