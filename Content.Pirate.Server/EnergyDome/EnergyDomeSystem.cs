using Content.Shared.Damage.Systems; // Pirate: upstream damage namespace migration.
using System;
using System.Numerics;
using Content.Pirate.Shared.EnergyDome;
using Content.Shared.DeviceLinking.Events;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Actions;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.Components;
using Content.Shared.PowerCell;
using Content.Shared.PowerCell.Components;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Timing;
using Content.Shared.Toggleable;
using Content.Shared.Verbs;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Collision.Shapes;
using Robust.Shared.Physics.Events;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.EnergyDome;

public sealed partial class EnergyDomeSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly BatterySystem _battery = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly UseDelaySystem _useDelay = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly PowerCellSystem _powerCell = default!;
    [Dependency] private readonly DeviceLinkSystem _signalSystem = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;

    public override void Initialize()
    {
        base.Initialize();

        //Generator events
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, MapInitEvent>(OnInit);

        SubscribeLocalEvent<EnergyDomeGeneratorComponent, ActivateInWorldEvent>(OnActivatedInWorld);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, SignalReceivedEvent>(OnSignalReceived);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, GetItemActionsEvent>(OnGetActions);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, ToggleActionEvent>(OnToggleAction);

        SubscribeLocalEvent<EnergyDomeGeneratorComponent, PowerCellChangedEvent>(OnPowerCellChanged);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, PowerCellSlotEmptyEvent>(OnPowerCellSlotEmpty);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, ChargeChangedEvent>(OnChargeChanged);

        SubscribeLocalEvent<EnergyDomeGeneratorComponent, EntParentChangedMessage>(OnParentChanged);

        SubscribeLocalEvent<EnergyDomeGeneratorComponent, GetVerbsEvent<ActivationVerb>>(AddToggleDomeVerb);
        SubscribeLocalEvent<EnergyDomeGeneratorComponent, ExaminedEvent>(OnExamine);


        SubscribeLocalEvent<EnergyDomeGeneratorComponent, ComponentRemove>(OnComponentRemove);

        //Dome events
        SubscribeLocalEvent<EnergyDomeComponent, DamageChangedEvent>(OnDomeDamaged);
        SubscribeLocalEvent<EnergyDomeComponent, PreventCollideEvent>(OnDomePreventCollide);

        // Stamina hits bypass DamageChangedEvent; SharedStaminaSystem owns the stamina-component events.
        // ImpactMarksSystem handles ProjectileComponent. Listen on the projectile transform instead.
        SubscribeLocalEvent<TransformComponent, ProjectileHitEvent>(OnStaminaProjectileHit);
        SubscribeLocalEvent<ThrownItemComponent, ThrowDoHitEvent>(OnStaminaThrowHit);
    }


    private void OnInit(Entity<EnergyDomeGeneratorComponent> generator, ref MapInitEvent args)
    {
        if (generator.Comp.CanDeviceNetworkUse)
            _signalSystem.EnsureSinkPorts(generator, generator.Comp.TogglePort, generator.Comp.OnPort, generator.Comp.OffPort);
    }

    //different ways of use

    private void OnSignalReceived(Entity<EnergyDomeGeneratorComponent> generator, ref SignalReceivedEvent args)
    {
        if (!generator.Comp.CanDeviceNetworkUse)
            return;

        if (args.Port == generator.Comp.OnPort)
        {
            AttemptToggle(generator, true);
        }
        if (args.Port == generator.Comp.OffPort)
        {
            AttemptToggle(generator, false);
        }
        if (args.Port == generator.Comp.TogglePort)
        {
            AttemptToggle(generator, !generator.Comp.Enabled);
        }
    }

    private void OnAfterInteract(Entity<EnergyDomeGeneratorComponent> generator, ref AfterInteractEvent args)
    {
        if (generator.Comp.CanInteractUse)
            AttemptToggle(generator, !generator.Comp.Enabled);
    }

    private void OnActivatedInWorld(Entity<EnergyDomeGeneratorComponent> generator, ref ActivateInWorldEvent args)
    {
        if (generator.Comp.CanInteractUse)
            AttemptToggle(generator, !generator.Comp.Enabled);
    }

    private void OnExamine(Entity<EnergyDomeGeneratorComponent> generator, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString(
            (generator.Comp.Enabled)
            ? "energy-dome-on-examine-is-on-message"
            : "energy-dome-on-examine-is-off-message"
            ));
    }

    private void AddToggleDomeVerb(Entity<EnergyDomeGeneratorComponent> generator, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || !generator.Comp.CanInteractUse)
            return;

        var @event = args;
        ActivationVerb verb = new()
        {
            Text = Loc.GetString("energy-dome-verb-toggle"),
            Act = () => AttemptToggle(generator, !generator.Comp.Enabled)
        };

        args.Verbs.Add(verb);
    }
    private void OnGetActions(Entity<EnergyDomeGeneratorComponent> generator, ref GetItemActionsEvent args)
    {
        if (generator.Comp.CanInteractUse)
            args.AddAction(ref generator.Comp.ToggleActionEntity, generator.Comp.ToggleAction);
    }

    private void OnToggleAction(Entity<EnergyDomeGeneratorComponent> generator, ref ToggleActionEvent args)
    {
        if (args.Handled)
            return;

        AttemptToggle(generator, !generator.Comp.Enabled);

        args.Handled = true;
    }

    // System interactions

    private void OnPowerCellSlotEmpty(Entity<EnergyDomeGeneratorComponent> generator, ref PowerCellSlotEmptyEvent args)
    {
        TurnOff(generator, true);
    }

    private void OnPowerCellChanged(Entity<EnergyDomeGeneratorComponent> generator, ref PowerCellChangedEvent args)
    {
        if (args.Ejected || !_powerCell.HasDrawCharge(generator.Owner))
            TurnOff(generator, true);
    }

    private void OnChargeChanged(Entity<EnergyDomeGeneratorComponent> generator, ref ChargeChangedEvent args)
    {
        if (args.CurrentCharge == 0)
            TurnOff(generator, true);
    }
    private void OnDomeDamaged(Entity<EnergyDomeComponent> dome, ref DamageChangedEvent args)
    {
        if (args.DamageDelta == null)
            return;

        DrainGeneratorForDome(dome, args.DamageDelta.GetTotal().Float());
    }

    private void OnStaminaProjectileHit(Entity<TransformComponent> ent, ref ProjectileHitEvent args)
    {
        if (TryComp<StaminaDamageOnCollideComponent>(ent, out var stamina) &&
            HasComp<ProjectileComponent>(ent) &&
            TryComp<EnergyDomeComponent>(args.Target, out var domeComp))
        {
            DrainGeneratorForDome((args.Target, domeComp), stamina.Damage);
        }
    }

    private void OnStaminaThrowHit(Entity<ThrownItemComponent> ent, ref ThrowDoHitEvent args)
    {
        if (TryComp<StaminaDamageOnCollideComponent>(ent, out var stamina) &&
            TryComp<EnergyDomeComponent>(args.Target, out var domeComp))
        {
            DrainGeneratorForDome((args.Target, domeComp), stamina.Damage);
        }
    }

    private void DrainGeneratorForDome(Entity<EnergyDomeComponent> dome, float damageAmount)
    {
        if (damageAmount <= 0f || dome.Comp.Generator is not { } generatorUid)
            return;

        if (!TryComp<EnergyDomeGeneratorComponent>(generatorUid, out var generatorComp))
            return;

        var energyLeak = damageAmount * generatorComp.DamageEnergyDraw;

        _audio.PlayPvs(generatorComp.ParrySound, dome);

        if (HasComp<PowerCellDrawComponent>(generatorUid))
        {
            _powerCell.TryGetBatteryFromSlot(generatorUid, out var cell);
            if (cell != null)
            {
                _battery.UseCharge(cell.Value.AsNullable(), energyLeak);

                if (_battery.GetCharge(cell.Value.AsNullable()) == 0)
                    TurnOff((generatorUid, generatorComp), true);
            }
        }

        //it seems to me it would not work well to hang both a powercell and an internal battery with wire charging on the object....
        if (TryComp<BatteryComponent>(generatorUid, out var battery)) {
            _battery.UseCharge(generatorUid, energyLeak);

            if (_battery.GetCharge((generatorUid, battery)) == 0)
                TurnOff((generatorUid, generatorComp), true);
        }
    }

    private void OnDomePreventCollide(Entity<EnergyDomeComponent> dome, ref PreventCollideEvent args)
    {
        if (args.Cancelled ||
            !dome.Comp.AllowProjectilesFromInside ||
            !TryComp<ProjectileComponent>(args.OtherEntity, out var projectile) ||
            projectile.Shooter is not { } shooter ||
            args.OurFixture.Shape is not PhysShapeCircle shape)
            return;

        if (IsProjectileFromInsideDome(dome.Owner, shooter, shape))
            args.Cancelled = true;
    }

    private bool IsProjectileFromInsideDome(EntityUid dome, EntityUid shooter, PhysShapeCircle shape)
    {
        if (IsPositionInsideDome(dome, shooter, shape))
            return true;

        // Some automated weapons use the weapon entity as Shooter. Resolve its outer
        // container so a weapon held by someone under the dome gets the same treatment.
        if (!TryComp<TransformComponent>(shooter, out var shooterTransform) ||
            !_container.TryGetOuterContainer(shooter, shooterTransform, out var container))
            return false;

        return IsPositionInsideDome(dome, container.Owner, shape);
    }

    private bool IsPositionInsideDome(EntityUid dome, EntityUid candidate, PhysShapeCircle shape)
    {
        if (!TryComp<TransformComponent>(dome, out var domeTransform) ||
            !TryComp<TransformComponent>(candidate, out var candidateTransform) ||
            candidateTransform.MapID != domeTransform.MapID)
        {
            return false;
        }

        var domeCenter = Vector2.Transform(shape.Position, _transform.GetWorldMatrix(domeTransform));
        var candidatePosition = _transform.GetWorldPosition(candidateTransform);
        var offset = candidatePosition - domeCenter;
        return offset.LengthSquared() <= shape.Radius * shape.Radius;
    }

    private void OnParentChanged(Entity<EnergyDomeGeneratorComponent> generator, ref EntParentChangedMessage args)
    {
        if (!generator.Comp.Enabled)
            return;

        var generatorUid = generator.Owner;

        // Container transfers briefly expose an intermediate parent. Check after the move is complete
        // so moving an active generator between a hand, pocket, and carried storage keeps it enabled.
        Timer.Spawn(0, () =>
        {
            if (!TryComp<EnergyDomeGeneratorComponent>(generatorUid, out var component) ||
                !component.Enabled ||
                GetProtectedEntity(generatorUid) == component.DomeParentEntity)
            {
                return;
            }

            TurnOff((generatorUid, component), false);
        });
    }

    private void OnComponentRemove(Entity<EnergyDomeGeneratorComponent> generator, ref ComponentRemove args)
    {
        TurnOff(generator, false);
    }

    // Functional

    public bool AttemptToggle(Entity<EnergyDomeGeneratorComponent> generator, bool status)
    {
        if (TryComp<UseDelayComponent>(generator, out var useDelay) && _useDelay.IsDelayed((generator.Owner, useDelay)))
        {
            _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
            _popup.PopupEntity(
                    Loc.GetString("energy-dome-recharging"),
                    generator);
            return false;
        }

        if (TryComp<PowerCellSlotComponent>(generator, out var powerCellSlot))
        {
            if (!_powerCell.TryGetBatteryFromSlotOrEntity(generator.Owner, out var cell))
            {
                _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
                _popup.PopupEntity(
                    Loc.GetString("energy-dome-no-cell"),
                    generator);
                return false;
            }

            if (!_powerCell.HasDrawCharge(generator.Owner))
            {
                _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
                _popup.PopupEntity(
                    Loc.GetString("energy-dome-no-power"),
                    generator);
                return false;
            }
        }

        if (TryComp<BatteryComponent>(generator, out var battery))
        {
            if (_battery.GetCharge((generator.Owner, battery)) == 0)
            {
                _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
                _popup.PopupEntity(
                    Loc.GetString("energy-dome-no-power"),
                    generator);
                return false;
            }
        }

        if (status && !generator.Comp.Enabled && HasActiveDome(GetProtectedEntity(generator)))
        {
            _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
            _popup.PopupEntity(
                Loc.GetString("energy-dome-already-active"),
                generator);
            return false;
        }

        Toggle(generator, status);
        return true;
    }

    private bool HasActiveDome(EntityUid protectedEntity)
    {
        var enumerator = Transform(protectedEntity).ChildEnumerator;
        while (enumerator.MoveNext(out var child))
        {
            if (HasComp<EnergyDomeComponent>(child) && !EntityManager.IsQueuedForDeletion(child))
                return true;
        }

        return false;
    }

    private void Toggle(Entity<EnergyDomeGeneratorComponent> generator, bool status)
    {
        if (status)
            TurnOn(generator);
        else
            TurnOff(generator, false);
    }

    private void TurnOn(Entity<EnergyDomeGeneratorComponent> generator)
    {
        if (generator.Comp.Enabled)
            return;

        var protectedEntity = GetProtectedEntity(generator);

        var newDome = Spawn(generator.Comp.DomePrototype, Transform(protectedEntity).Coordinates);
        generator.Comp.DomeParentEntity = protectedEntity;
        _transform.SetParent(newDome, protectedEntity);

        if (TryComp<EnergyDomeComponent>(newDome, out var domeComp))
        {
            domeComp.Generator = generator;
            ApplyDomeSpriteScale((newDome, domeComp));
        }

        _powerCell.SetDrawEnabled(generator.Owner, true);
        if (TryComp<BatterySelfRechargerComponent>(generator, out var recharger) &&
            TryComp<BatteryComponent>(generator, out var battery))
        {
            recharger.NextAutoRecharge = null;
            Dirty(generator.Owner, recharger);
            _battery.RefreshChargeRate((generator.Owner, battery));
        }

        generator.Comp.SpawnedDome = newDome;
        _audio.PlayPvs(generator.Comp.TurnOnSound, generator);
        generator.Comp.Enabled = true;
    }

    private void TurnOff(Entity<EnergyDomeGeneratorComponent> generator, bool startReloading)
    {
        if (!generator.Comp.Enabled)
            return;

        generator.Comp.Enabled = false;
        QueueDel(generator.Comp.SpawnedDome);

        _powerCell.SetDrawEnabled(generator.Owner, false);
        if (TryComp<BatterySelfRechargerComponent>(generator, out var recharger) &&
            TryComp<BatteryComponent>(generator, out var battery) &&
            generator.Comp.AlwaysCharge == false)
        {
            recharger.NextAutoRecharge = TimeSpan.MaxValue;
            Dirty(generator.Owner, recharger);
            _battery.RefreshChargeRate((generator.Owner, battery));
        }

        _audio.PlayPvs(generator.Comp.TurnOffSound, generator);
        if (startReloading)
        {
            _audio.PlayPvs(generator.Comp.EnergyOutSound, generator);
            if (TryComp<UseDelayComponent>(generator, out var useDelay))
            {
                _useDelay.TryResetDelay(new Entity<UseDelayComponent>(generator, useDelay));
            }
        }
    }

    // Util

    private EntityUid GetProtectedEntity(EntityUid entity)
    {
        return (_container.TryGetOuterContainer(entity, Transform(entity), out var container))
            ? container.Owner
            : entity;
    }

    private void ApplyDomeSpriteScale(Entity<EnergyDomeComponent> dome)
    {
        if (!TryComp<FixturesComponent>(dome, out var fixtures) ||
            !fixtures.Fixtures.TryGetValue("fix1", out var fixture) ||
            fixture.Shape is not PhysShapeCircle circle ||
            dome.Comp.SpriteReferenceRadius <= 0f)
        {
            return;
        }

        var scale = circle.Radius / dome.Comp.SpriteReferenceRadius;
        _appearance.SetData(dome.Owner, EnergyDomeVisuals.Scale, scale);
    }
}
