// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Genetics.Mutations;
using Content.Shared.Body.Systems;
using Content.Shared.Interaction;

namespace Content.Pirate.Shared.Genetics.Interaction;

public sealed partial class ExtraReachSystem : EntitySystem
{
    [Dependency] private readonly SharedBodySystem _body = default!;

    [SubscribeLocalEvent(before: [typeof(TelekinesisSystem)])]
    private void OnRange(Entity<ExtraReachComponent> ent, ref InRangeOverrideEvent args)
    {
        args.Range += ent.Comp.Bonus;
    }

    [SubscribeLocalEvent(before: [typeof(TelekinesisSystem)])]
    private void OnBodyRange(Entity<MutatableComponent> ent, ref InRangeOverrideEvent args)
    {
        if (Count<ExtraReachComponent>() == 0)
            return;

        // Range checks only read the current limbs, so no snapshot is needed.
        foreach (var (uid, part) in _body.GetBodyChildren(ent.Owner))
        {
            if (part.Enabled && TryComp<ExtraReachComponent>(uid, out var reach))
                args.Range += reach.Bonus;
        }
    }
}
