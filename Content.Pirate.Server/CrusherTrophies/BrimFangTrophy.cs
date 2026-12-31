using System.Collections.Generic;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.Brimdemon;

[RegisterComponent]
public sealed partial class CrusherTrophyBrimFangComponent : Component
{
    [DataField(required: true)] public DamageSpecifier StructuralDamage = default!;
    [DataField(required: true)] public DamageSpecifier CreatureDamage = default!;
    [DataField(required: true)] public List<EntProtoId> LavalandParents = new();
}

public sealed partial class CrusherTrophyBrimFangSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CrusherTrophyBrimFangComponent, MeleeHitEvent>(OnHit);
    }

    private void OnHit(Entity<CrusherTrophyBrimFangComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit)
            return;

        args.BonusDamage += ent.Comp.StructuralDamage;

        foreach (var target in args.HitEntities)
        {
            if (target == args.User
                || !HasComp<MobStateComponent>(target)
                || _mobState.IsDead(target)
                || !IsLavaland(ent.Comp, target))
                continue;

            _damageable.TryChangeDamage(target, ent.Comp.CreatureDamage, origin: args.User);
        }
    }

    private bool IsLavaland(CrusherTrophyBrimFangComponent comp, EntityUid target)
    {
        if (MetaData(target).EntityPrototype?.ID is not { } id)
            return false;

        EntProtoId targetProto = id;
        if (comp.LavalandParents.Contains(targetProto))
            return true;

        foreach (var (parentId, _) in _prototype.EnumerateAllParents<EntityPrototype>(id, includeSelf: false))
        {
            if (comp.LavalandParents.Contains(parentId))
                return true;
        }

        return false;
    }
}