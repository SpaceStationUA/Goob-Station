// Adapted from wega-team/ss14-wega #534 and #538.
using System.Linq;
using Content.Goobstation.Shared.Teleportation.Systems;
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
using Robust.Shared.Map;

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
    [Dependency] private readonly TeleportSystem _teleport = default!;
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

    private bool TryActivate(Entity<ModularSuitActionHolderComponent> suit, BaseActionEvent args, bool deferDeactivation = false)
    {
        if (args.Handled
            || !TryFindModuleByAction(suit, args.Action, out var module)
            || !TryComp<ModularSuitModuleComponent>(module, out var component)
            || !component.IsActive)
            return false;

        var attempt = new ModularSuitModuleAttemptEvent(suit.Owner);
        RaiseLocalEvent(module.Value, ref attempt);
        if (attempt.Cancelled || !ModularSuit.TryUseCoreCharge(suit.Owner, component.PowerInstanceUsage, deferDeactivation))
            return false;

        args.Handled = true;
        return true;
    }

    private void OnTeleport(Entity<ModularSuitActionHolderComponent> suit, ref ActivateTeleporterModuleEvent args)
    {
        if (args.Handled || !_transform.IsValid(args.Target))
            return;

        // Resolve the world position before teleporting. The selected entity may even be the wearer.
        var target = _transform.ToMapCoordinates(args.Target);
        if (target.MapId == MapId.Nullspace || target.MapId != Transform(args.Performer).MapID
            || !float.IsFinite(target.Position.X) || !float.IsFinite(target.Position.Y)
            || !_interaction.InRangeUnobstructed(args.Performer, target, 16f, CollisionGroup.Opaque, popup: true))
            return;

        var destination = _transform.ToCoordinates(target);
        if (!_transform.IsValid(destination)
            || !_teleport.CanTeleport(args.Performer, predicted: false)
            || !TryActivate(suit, args))
            return;

        _teleport.TeleportSingle(args.Performer, destination, args.Performer, predicted: false, force: true);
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
        // Keep the controller's EMP ward until the pulse ends, even on the last charge.
        if (TryActivate(suit, args, deferDeactivation: true))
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
        if (args.Handled || !_trauma.TryGetBodyTraumas(args.Performer, out var traumas)
            || !traumas.Any(trauma => HasComp<TraumaBloodlossComponent>(trauma))
            || !TryActivate(suit, args))
            return;

        // Pirate models persistent internal bleeding as trauma with a blood loss component.
        foreach (var trauma in traumas)
        {
            if (!TryComp<TraumaBloodlossComponent>(trauma, out var bleed))
                continue;

            var amount = bleed.Amount;
            _trauma.RemoveTrauma(trauma);
            _bloodstream.TryModifyBleedAmount(args.Performer, -amount);
        }
    }
}
