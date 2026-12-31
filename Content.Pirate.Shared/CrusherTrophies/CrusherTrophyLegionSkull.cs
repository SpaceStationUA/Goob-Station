using Content.Shared._Lavaland.Procedural.Components;
using Content.Shared.Weapons.Melee.Events;

namespace Content.Pirate.Shared.CrusherTrophies;

[RegisterComponent]
public sealed partial class CrusherTrophyLegionSkullComponent : Component
{
    [DataField] public float BonusAttackRate = 0.1f;
}

public sealed class CrusherTrophyLegionSkullSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CrusherTrophyLegionSkullComponent, GetMeleeAttackRateEvent>(OnGetAttackRate);
    }

    private void OnGetAttackRate(Entity<CrusherTrophyLegionSkullComponent> ent, ref GetMeleeAttackRateEvent args)
    {
        if (!HasComp<LavalandMapComponent>(Transform(ent).MapUid))
            return;

        args.Rate += ent.Comp.BonusAttackRate;
    }
}
