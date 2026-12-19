// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.Grab;
using Content.Goobstation.Common.MartialArts;
using Content.Goobstation.Shared.GrabIntent;
using Content.Goobstation.Shared.MartialArts;
using Content.Goobstation.Shared.MartialArts.Components;
using Content.Pirate.Shared.AntagArsenal;
using Content.Shared._White.Grab;
using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Damage.Systems;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Popups;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Weapons.Melee;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Server.AntagArsenal;

[RegisterComponent]
public sealed partial class GrantWrestlingComponent : GrantMartialArtKnowledgeComponent
{
    public override MartialArtsForms MartialArtsForm { get; set; } = MartialArtsForms.Wrestling;

    [DataField]
    public EntityUid? Chair;
}

/// <summary>
/// OmuStation wrestling adapted to Pirate's grab stages and martial art switching.
/// The belt teaches a temporary form only to a wearer without an existing style.
/// </summary>
public sealed partial class WrestlingSystem : EntitySystem
{
    [Dependency] private SharedMartialArtsSystem _arts = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private GrabIntentSystem _grab = default!;
    [Dependency] private PullingSystem _pulling = default!;
    [Dependency] private GrabThrownSystem _throw = default!;
    [Dependency] private DamageableSystem _damage = default!;
    [Dependency] private SharedStaminaSystem _stamina = default!;
    [Dependency] private SharedStunSystem _stun = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private FoldableSystem _foldable = default!;

    private static readonly EntProtoId Chair = "ChairFoldingSteel";
    private static readonly EntProtoId HoldCooldown = "StatusEffectWrestlingRecovery";
    private static readonly EntProtoId KickCooldown = "StatusEffectWrestlingCharge";

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GrantWrestlingComponent, GotEquippedEvent>(OnEquipped);
        SubscribeLocalEvent<GrantWrestlingComponent, GotUnequippedEvent>(OnUnequipped);
        SubscribeLocalEvent<GrantWrestlingComponent, SummonSteelChairActionEvent>(OnSummon);
        SubscribeLocalEvent<CanPerformComboComponent, WrestlingPerformedEvent>(OnCombo);
    }

    private void OnEquipped(Entity<GrantWrestlingComponent> ent, ref GotEquippedEvent args)
    {
        var wearer = args.Equipee;
        if (args.SlotFlags != SlotFlags.BELT || !HasComp<MeleeWeaponComponent>(wearer))
            return;

        if (HasComp<MartialArtsKnowledgeComponent>(wearer) || HasComp<CanPerformComboComponent>(wearer))
        {
            _popup.PopupEntity(Loc.GetString("cqc-fail-knowanother"), wearer, wearer);
            return;
        }

        if (_arts.TryGrantMartialArt(wearer, ent.Comp))
            _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/boxingbell.ogg"), wearer);
    }

    private void OnUnequipped(Entity<GrantWrestlingComponent> ent, ref GotUnequippedEvent args)
    {
        var wearer = args.Equipee;
        if (args.SlotFlags != SlotFlags.BELT ||
            !TryComp<MartialArtsKnowledgeComponent>(wearer, out var style) ||
            style.MartialArtsForm != MartialArtsForms.Wrestling)
            return;

        if (TryComp<PullerComponent>(wearer, out var puller) &&
            puller.Pulling is { } target &&
            TryComp<ArmbarredComponent>(target, out var armbar) && armbar.Puller == wearer)
            Release(wearer, target);

        // Wrestling has no fist damage bonus. Preserve changes from other systems.
        RemComp<CanPerformComboComponent>(wearer);
        RemComp<MartialArtsKnowledgeComponent>(wearer);
    }

    private void OnSummon(Entity<GrantWrestlingComponent> ent, ref SummonSteelChairActionEvent args)
    {
        var user = args.Performer;
        if (args.Handled || !_inventory.TryGetSlotEntity(user, "belt", out var belt) || belt != ent.Owner)
            return;

        if (!_hands.TryGetEmptyHand(user, out _))
        {
            _popup.PopupEntity(Loc.GetString("pirate-wrestling-hands-full"), user, user);
            return;
        }

        if (ent.Comp.Chair is not { } chair || Deleted(chair))
        {
            chair = SpawnAttachedTo(Chair, Transform(user).Coordinates);
            ent.Comp.Chair = chair;
        }
        // Do not teleport a chair out of someone else's hand, locker, or another map.
        else if (_containers.IsEntityInContainer(chair) || Transform(chair).Anchored ||
            Transform(chair).MapID != Transform(user).MapID ||
            _transform.GetMapCoordinates(chair).InRange(_transform.GetMapCoordinates(user), 20f))
        {
            _popup.PopupEntity(Loc.GetString("pirate-wrestling-chair-busy"), user, user);
            return;
        }

        if (TryComp<FoldableComponent>(chair, out var foldable) && !foldable.IsFolded &&
            !_foldable.TrySetFolded(chair, foldable, true, user))
            return;

        args.Handled = _hands.TryPickupAnyHand(user, chair);
    }

    private void OnCombo(Entity<CanPerformComboComponent> ent, ref WrestlingPerformedEvent args)
    {
        if (!_proto.TryIndex(ent.Comp.BeingPerformed, out var combo) ||
            combo.MartialArtsForm != MartialArtsForms.Wrestling ||
            !_arts.TryUseMartialArt(ent, combo, out var target, out var down) ||
            !_inventory.TryGetSlotEntity(ent.Owner, "belt", out var belt) ||
            !HasComp<GrantWrestlingComponent>(belt))
            return;

        var direction = _transform.GetMapCoordinates(target).Position - _transform.GetMapCoordinates(ent.Owner).Position;
        var distance = direction.Length();
        var unit = distance > 0.001f ? direction / distance : Vector2.Zero;
        var duration = combo.ParalyzeTime;
        var damage = combo.ExtraDamage;
        var stamina = combo.StaminaDamage;
        var selfDown = args.SelfKnockdownTime;

        switch (combo.ID)
        {
            case "WrestlingSuplex" when !down:
                Release(ent, target);
                if (unit != Vector2.Zero)
                    _throw.Throw(target, ent, -unit * (distance + 0.5f), combo.ThrownSpeed, behavior: false);
                break;
            case "WrestlingRko" when !down:
                Release(ent, target);
                if (distance > 0.4f)
                    _throw.Throw(ent, target, unit * (distance - 0.4f), combo.ThrownSpeed);
                break;
            case "WrestlingDdt":
                if (down)
                {
                    damage *= 0.5f;
                    stamina = 0;
                    duration = selfDown = TimeSpan.Zero;
                }
                break;
            case "WrestlingDropkick" when !down:
                // A standing disarm can still start RKO or an elbow drop.
                if (!TryComp<InputMoverComponent>(ent, out var mover) || !mover.HasDirectionalMovement ||
                    !mover.Sprinting || _status.HasStatusEffect(ent, KickCooldown) ||
                    !_status.TryAddStatusEffect(ent, KickCooldown, out _, TimeSpan.FromSeconds(3)))
                    return;

                Release(ent, target);
                DealDamage(ent, ent, 5);
                if (unit != Vector2.Zero)
                    _throw.Throw(target, ent, unit, combo.ThrownSpeed, behavior: false);
                break;
            case "WrestlingElbowDrop" when down:
                _stun.TryUpdateParalyzeDuration(target, duration);
                duration = TimeSpan.Zero;
                if (unit != Vector2.Zero)
                    _throw.Throw(ent, target, direction, combo.ThrownSpeed);
                break;
            case "WrestlingSubmission" when down:
                if (!TryHold(ent, target, ref duration))
                    return;
                break;
            case "WrestlingPowerbomb" when down:
                if (!TryComp<ArmbarredComponent>(target, out var armbar) || armbar.Puller != ent.Owner)
                    return;

                Release(ent, target);
                _audio.PlayPvs(new SoundPathSpecifier("/Audio/Weapons/boxingbell.ogg"), target);
                break;
            default:
                return;
        }

        ent.Comp.LastAttacks.Clear();
        if (damage > 0)
            DealDamage(ent, target, damage);
        if (stamina > 0)
            _stamina.TakeStaminaDamage(target, stamina, source: ent);
        if (duration > TimeSpan.Zero)
            _stun.TryKnockdown(target, duration, true, true, combo.DropItems);
        if (selfDown > TimeSpan.Zero)
            _stun.TryKnockdown(ent.Owner, selfDown, true, true, false);

        _audio.PlayPvs(args.Sound, target);
        _arts.ComboPopup(ent, target, combo.Name);
    }

    private bool TryHold(Entity<CanPerformComboComponent> user, EntityUid target, ref TimeSpan duration)
    {
        if (!TryComp<PullerComponent>(user, out var puller) || puller.Pulling != target ||
            !TryComp<GrabIntentComponent>(user, out var intent) ||
            !TryComp<PullableComponent>(target, out var pullable) || pullable.Puller != user.Owner ||
            !TryComp<GrabbableComponent>(target, out var grabbable) || HasComp<ArmbarredComponent>(target))
            return false;

        // Per-target immunity also covers switching wrestlers or swapping belts.
        if (_status.HasStatusEffect(target, HoldCooldown) ||
            !_status.TryAddStatusEffect(target, HoldCooldown, out _, TimeSpan.FromSeconds(10)))
        {
            _popup.PopupEntity(Loc.GetString("pirate-wrestling-recovering"), user, user);
            return false;
        }

        // Grab stage changes raise a fresh Grab attack synchronously.
        user.Comp.LastAttacks.Clear();
        if ((intent.GrabStage != GrabStage.Suffocate || grabbable.GrabStage != GrabStage.Suffocate) &&
            !_grab.TrySetGrabStages((user, puller, intent), (target, pullable, grabbable), GrabStage.Suffocate))
        {
            // A failed grab can already have changed stages while allocating virtual hands.
            Release(user, target);
            _status.TryRemoveStatusEffect(target, HoldCooldown);
            return false;
        }

        var resistance = new BeforeStaminaDamageEvent(1f);
        RaiseLocalEvent(target, ref resistance);
        duration *= resistance.Value;
        AddComp<ArmbarredComponent>(target).Puller = user;
        return true;
    }

    private void Release(EntityUid user, EntityUid target)
    {
        if (TryComp<PullableComponent>(target, out var pullable) && pullable.Puller == user)
            _pulling.TryStopPull(target, pullable, user, true);
    }

    private void DealDamage(EntityUid user, EntityUid target, float amount)
    {
        var damage = new DamageSpecifier { DamageDict = { { "Blunt", amount } } };
        _damage.TryChangeDamage(target, damage, origin: user);
    }
}
