// Adapted from wega-team/ss14-wega #534 and #538.
using Content.Pirate.Shared.ModularSuit;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared.Actions;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Emp;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Physics;
using Content.Shared.StatusEffectNew;

namespace Content.Pirate.Server.ModularSuit;

public sealed partial class AnomalyModuleHandler : ModuleActionHandler
{
    [Dependency] private readonly SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedEmpSystem _emp = default!;
    [Dependency] private readonly HungerSystem _hunger = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ModularSuitActionHolderComponent, ActivateTeleporterModuleEvent>(OnTeleport);
        SubscribeLocalEvent<ModularSuitActionHolderComponent, AntiGravitationEvent>(OnGravity);
        SubscribeLocalEvent<ModularSuitActionHolderComponent, ModuleEMPEvent>(OnEmp);
        SubscribeLocalEvent<ModularSuitActionHolderComponent, DamageOnActionModuleEvent>(OnHeal);
        SubscribeLocalEvent<ModularSuitActionHolderComponent, ModuleHealSurgeyEvent>(OnSurgery);
    }

    private bool TryActivate(Entity<ModularSuitActionHolderComponent> suit, BaseActionEvent args)
    {
        if (args.Handled
            || !TryFindModuleByAction(suit, args.Action, out var module)
            || !TryComp<ModularSuitModuleComponent>(module, out var component)
            || !component.IsActive)
            return false;

        var attempt = new ModularSuitModuleAttemptEvent(suit.Owner);
        RaiseLocalEvent(module.Value, ref attempt);
        if (attempt.Cancelled || !ModularSuit.TryUseCoreCharge(suit.Owner, component.PowerInstanceUsage))
            return false;

        args.Handled = true;
        return true;
    }

    private void OnTeleport(Entity<ModularSuitActionHolderComponent> suit, ref ActivateTeleporterModuleEvent args)
    {
        var transform = Transform(args.Performer);
        if (transform.MapID != _transform.GetMapId(args.Target)
            || !_interaction.InRangeUnobstructed(args.Performer, args.Target, 16f, CollisionGroup.Opaque, popup: true)
            || !TryActivate(suit, args))
            return;

        _transform.SetCoordinates(args.Performer, args.Target);
        _transform.AttachToGridOrMap(args.Performer, transform);
        Audio.PlayPvs(args.ActivationSound, args.Performer);
    }

    private void OnGravity(Entity<ModularSuitActionHolderComponent> suit, ref AntiGravitationEvent args)
    {
        if (!TryActivate(suit, args))
            return;

        foreach (var target in _lookup.GetEntitiesInRange<MobStateComponent>(Transform(args.Performer).Coordinates, 10f))
        {
            if (target.Owner != args.Performer)
                _status.TrySetStatusEffectDuration(target.Owner, "ModularSuitWeightless", TimeSpan.FromSeconds(15));
        }

        Audio.PlayPvs(args.ActivationSound, args.Performer);
    }

    private void OnEmp(Entity<ModularSuitActionHolderComponent> suit, ref ModuleEMPEvent args)
    {
        if (TryActivate(suit, args))
            _emp.EmpPulse(Transform(args.Performer).Coordinates, 4f, 75000f, TimeSpan.FromSeconds(8), args.Performer);
    }

    private void OnHeal(Entity<ModularSuitActionHolderComponent> suit, ref DamageOnActionModuleEvent args)
    {
        var user = args.Performer;
        if (!TryComp<HungerComponent>(user, out var hunger) || !HasComp<DamageableComponent>(user))
            return;

        if (_hunger.GetHunger(hunger) < args.HungerPerUse)
        {
            Popup.PopupEntity(Loc.GetString("modsuit-action-too-hungry"), user, user);
            return;
        }

        if (!TryActivate(suit, args))
            return;

        _hunger.ModifyHunger(user, -args.HungerPerUse, hunger);
        _damage.TryChangeDamage(user, args.Damage, ignoreResistances: true, interruptsDoAfters: false);
    }

    private void OnSurgery(Entity<ModularSuitActionHolderComponent> suit, ref ModuleHealSurgeyEvent args)
    {
        if (!TryActivate(suit, args) || !_trauma.TryGetBodyTraumas(args.Performer, out var traumas))
            return;

        // Pirate models persistent internal bleeding as trauma with a blood loss component.
        foreach (var trauma in traumas)
        {
            if (!TryComp<TraumaBloodlossComponent>(trauma, out var bleed))
                continue;

            _trauma.RemoveTrauma(trauma);
            _bloodstream.TryModifyBleedAmount(args.Performer, -bleed.Amount);
        }
    }
}
