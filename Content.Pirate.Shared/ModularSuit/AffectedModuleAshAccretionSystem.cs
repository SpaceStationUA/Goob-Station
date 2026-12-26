// Adapted from wega-team/ss14-wega #600.
using Content.Shared.Armor;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion;
using Content.Shared.Inventory;
using Content.Shared.Movement.Systems;
using Robust.Shared.GameStates;

namespace Content.Pirate.Shared.ModularSuit;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AffectedModuleAshAccretionComponent : Component
{
    [DataField(required: true), AutoNetworkedField]
    public DamageModifierSet Modifiers = new();

    [DataField, AutoNetworkedField]
    public float WalkModifier = 1f;

    [DataField, AutoNetworkedField]
    public float SprintModifier = 1f;

    [DataField, AutoNetworkedField]
    public float ExplosionCoefficient = 1f;

    [ViewVariables, AutoNetworkedField]
    public bool Engaged;
}

public sealed partial class AffectedModuleAshAccretionSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<AffectedModuleAshAccretionComponent, InventoryRelayedEvent<DamageModifyEvent>>(OnDamage,
            after: [typeof(SharedArmorSystem)]);
        SubscribeLocalEvent<AffectedModuleAshAccretionComponent, InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent>>(OnSpeed);
        SubscribeLocalEvent<AffectedModuleAshAccretionComponent, InventoryRelayedEvent<GetExplosionResistanceEvent>>(OnExplosion);
        SubscribeLocalEvent<AttachedModularSuitPartComponent, ArmorExamineEvent>(OnArmorExamine);
    }

    private void OnDamage(Entity<AffectedModuleAshAccretionComponent> ent, ref InventoryRelayedEvent<DamageModifyEvent> args)
    {
        if (ent.Comp.Engaged)
            args.Args.Damage = DamageSpecifier.ApplyModifierSet(args.Args.Damage, ent.Comp.Modifiers);
    }

    private void OnSpeed(Entity<AffectedModuleAshAccretionComponent> ent, ref InventoryRelayedEvent<RefreshMovementSpeedModifiersEvent> args)
    {
        if (ent.Comp.Engaged)
            args.Args.ModifySpeed(ent.Comp.WalkModifier, ent.Comp.SprintModifier);
    }

    private void OnExplosion(Entity<AffectedModuleAshAccretionComponent> ent, ref InventoryRelayedEvent<GetExplosionResistanceEvent> args)
    {
        if (ent.Comp.Engaged)
            args.Args.DamageCoefficient *= ent.Comp.ExplosionCoefficient;
    }

    private void OnArmorExamine(Entity<AttachedModularSuitPartComponent> ent, ref ArmorExamineEvent args)
    {
        if (!TryComp<AffectedModuleAshAccretionComponent>(ent.Comp.Suit, out var coating))
            return;

        args.Msg.PushNewline();
        args.Msg.PushNewline();
        args.Msg.AddMarkupOrThrow(Loc.GetString("modsuit-ash-accretion-armor-examine"));
        foreach (var (type, coefficient) in coating.Modifiers.Coefficients)
        {
            args.Msg.PushNewline();
            args.Msg.AddMarkupOrThrow(Loc.GetString("armor-coefficient-value",
                ("type", Loc.GetString("armor-damage-type-" + type.Id.ToLowerInvariant())),
                ("value", MathF.Round((1 - coefficient) * 100, 1))));
        }

        args.Msg.PushNewline();
        args.Msg.AddMarkupOrThrow(Loc.GetString("explosion-resistance-coefficient-value",
            ("value", MathF.Round((1 - coating.ExplosionCoefficient) * 100, 1))));
    }
}
