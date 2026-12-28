// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.EntityEffects;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Bathroom;

public sealed partial class AdjustBathroomNeedEntityEffectSystem : EntityEffectSystem<BathroomNeedsComponent, AdjustBathroomNeed>
{
    [Dependency] private SharedBathroomNeedsSystem _needs = default!;

    protected override void Effect(Entity<BathroomNeedsComponent> entity, ref EntityEffectEvent<AdjustBathroomNeed> args)
    {
        _needs.AdjustNeed(entity.AsNullable(), args.Effect.Need, args.Effect.Amount * args.Scale);
    }
}

/// <summary>
/// Fills the bladder or the bowel of the target.
/// </summary>
public sealed partial class AdjustBathroomNeed : EntityEffectBase<AdjustBathroomNeed>
{
    [DataField]
    public BathroomNeed Need = BathroomNeed.Bowel;

    [DataField(required: true)]
    public float Amount;

    public override string? EntityEffectGuidebookText(IPrototypeManager prototype, IEntitySystemManager entSys)
        => Loc.GetString("entity-effect-guidebook-adjust-bathroom-need",
            ("chance", Probability),
            ("need", Need.ToString().ToLowerInvariant()));
}
