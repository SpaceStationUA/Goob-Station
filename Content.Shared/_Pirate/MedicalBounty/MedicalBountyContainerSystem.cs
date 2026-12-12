// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Containers;

namespace Content.Shared._Pirate.MedicalBounty;

/// <summary>Use the same eligibility rule for drag previews, the Enter verb and actual insertion.</summary>
public sealed class MedicalBountyContainerSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MedicalBountyRedemptionComponent, ContainerIsInsertingAttemptEvent>(OnInsertAttempt);
    }

    private void OnInsertAttempt(Entity<MedicalBountyRedemptionComponent> ent, ref ContainerIsInsertingAttemptEvent args)
    {
        if (args.Container.ID == ent.Comp.BodyContainer && !HasComp<MedicalBountyComponent>(args.EntityUid))
            args.Cancel();
    }
}
