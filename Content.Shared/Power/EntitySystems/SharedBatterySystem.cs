using System.Diagnostics.CodeAnalysis;
using Content.Shared.Cargo;
using Content.Shared.Emp;
using Content.Shared.Examine;
using Content.Shared.Power.Components;
using Content.Shared.Rejuvenate;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Timing;

namespace Content.Shared.Power.EntitySystems;

/// <summary>
/// Responsible for <see cref="BatteryComponent"/>.
/// </summary>
public abstract partial class SharedBatterySystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!; // WD EDIT

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;

    private EntityQuery<EmpDisabledComponent> _disabledQuery; // Goobstation

    private readonly HashSet<EntityUid> _activeRechargers = new();
    private readonly HashSet<EntityUid> _activeBatteries = new();
    private readonly List<EntityUid> _rechargerRemovals = new();
    private readonly List<EntityUid> _batteryRemovals = new();
    private readonly List<(EntityUid Uid, bool Active)> _pendingRechargerUpdates = new();
    private readonly List<(EntityUid Uid, bool Active)> _pendingBatteryUpdates = new();
    private EntityQuery<BatteryComponent> _batteryQuery;
    private EntityQuery<BatterySelfRechargerComponent> _rechargerQuery;
    private EntityQuery<MetaDataComponent> _metaQuery;
    private bool _updating;

    public override void Initialize()
    {
        base.Initialize();

        _disabledQuery = GetEntityQuery<EmpDisabledComponent>();
        _batteryQuery = GetEntityQuery<BatteryComponent>();
        _rechargerQuery = GetEntityQuery<BatterySelfRechargerComponent>();
        _metaQuery = GetEntityQuery<MetaDataComponent>();

        SubscribeLocalEvent<BatteryComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<BatteryComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<BatteryComponent, EmpPulseEvent>(OnEmpPulse);
        SubscribeLocalEvent<BatteryComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<BatteryComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<BatteryComponent, PriceCalculationEvent>(CalculateBatteryPrice);
        SubscribeLocalEvent<BatteryComponent, ChangeChargeEvent>(OnChangeCharge);
        SubscribeLocalEvent<BatteryComponent, GetChargeEvent>(OnGetCharge);
        SubscribeLocalEvent<BatteryComponent, AfterAutoHandleStateEvent>(OnBatteryAfterAutoHandleState);
        SubscribeLocalEvent<BatteryComponent, ComponentRemove>(OnBatteryRemove);
        SubscribeLocalEvent<BatterySelfRechargerComponent, RefreshChargeRateEvent>(OnRefreshChargeRate);
        SubscribeLocalEvent<BatterySelfRechargerComponent, ComponentStartup>(OnRechargerStartup);
        SubscribeLocalEvent<BatterySelfRechargerComponent, ComponentRemove>(OnRechargerRemove);
        SubscribeLocalEvent<BatterySelfRechargerComponent, AfterAutoHandleStateEvent>(OnRechargerAfterAutoHandleState);
        SubscribeLocalEvent<BatteryVisualsComponent, ChargeChangedEvent>(OnVisualsChargeChanged);
        SubscribeLocalEvent<BatteryVisualsComponent, BatteryStateChangedEvent>(OnVisualsStateChanged);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        _activeRechargers.Clear();
        _activeBatteries.Clear();
        _rechargerRemovals.Clear();
        _batteryRemovals.Clear();
        _pendingRechargerUpdates.Clear();
        _pendingBatteryUpdates.Clear();
        _updating = false;
    }

    private void TrackBattery(EntityUid uid, BatteryComponent battery)
    {
        var active = battery.ChargeRate != 0f;
        if (_updating)
        {
            _pendingBatteryUpdates.Add((uid, active));
            return;
        }

        if (active)
            _activeBatteries.Add(uid);
        else
            _activeBatteries.Remove(uid);
    }

    private void TrackRecharger(EntityUid uid, BatterySelfRechargerComponent recharger)
    {
        var active = recharger.NextAutoRecharge != null;
        if (_updating)
        {
            _pendingRechargerUpdates.Add((uid, active));
            return;
        }

        if (active)
            _activeRechargers.Add(uid);
        else
            _activeRechargers.Remove(uid);
    }

    private void OnBatteryAfterAutoHandleState(Entity<BatteryComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        TrackBattery(ent.Owner, ent.Comp);
    }

    private void OnBatteryRemove(Entity<BatteryComponent> ent, ref ComponentRemove args)
    {
        if (_updating)
            _pendingBatteryUpdates.Add((ent.Owner, false));
        else
            _activeBatteries.Remove(ent.Owner);
    }

    private void OnRechargerAfterAutoHandleState(Entity<BatterySelfRechargerComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        TrackRecharger(ent.Owner, ent.Comp);
    }

    protected virtual void OnStartup(Entity<BatteryComponent> ent, ref ComponentStartup args)
    {
        // In case a recharging component was added before the battery component itself.
        // Doing this only on map init is not enough because the charge rate is not a datafield, but cached, so it would get lost when reloading the game.
        // If we would make it a datafield then the integration tests would complain about modifying it before map init.
        // Don't do this in case the battery is not net synced, because then the client would raise events overwriting the networked server state on spawn.
        if (ent.Comp.NetSyncEnabled)
            RefreshChargeRate(ent.AsNullable());

        TrackBattery(ent.Owner, ent.Comp);
    }

    private void OnMapInit(Entity<BatteryComponent> ent, ref MapInitEvent args)
    {
        SetCharge(ent.AsNullable(), ent.Comp.StartingCharge);
        RefreshChargeRate(ent.AsNullable());
    }

    private void OnRejuvenate(Entity<BatteryComponent> ent, ref RejuvenateEvent args)
    {
        SetCharge(ent.AsNullable(), ent.Comp.MaxCharge);
    }

    private void OnEmpPulse(Entity<BatteryComponent> ent, ref EmpPulseEvent args)
    {
        args.Affected = true;
        UseCharge(ent.AsNullable(), args.EnergyConsumption);
    }

    private void OnExamine(Entity<BatteryComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (!HasComp<ExaminableBatteryComponent>(ent))
            return;

        var chargePercentRounded = 0;
        var currentCharge = GetCharge(ent.AsNullable());
        if (ent.Comp.MaxCharge != 0)
            chargePercentRounded = (int)(100 * currentCharge / ent.Comp.MaxCharge);
        args.PushMarkup(
            Loc.GetString(
                "examinable-battery-component-examine-detail",
                ("percent", chargePercentRounded),
                ("markupPercentColor", "green")
            )
        );
    }

    /// <summary>
    /// Gets the price for the power contained in an entity's battery.
    /// </summary>
    private void CalculateBatteryPrice(Entity<BatteryComponent> ent, ref PriceCalculationEvent args)
    {
        args.Price += GetCharge(ent.AsNullable()) * ent.Comp.PricePerJoule;
    }

    private void OnChangeCharge(Entity<BatteryComponent> ent, ref ChangeChargeEvent args)
    {
        if (args.ResidualValue == 0)
            return;

        args.ResidualValue -= ChangeCharge(ent.AsNullable(), args.ResidualValue);
    }

    private void OnGetCharge(Entity<BatteryComponent> ent, ref GetChargeEvent args)
    {
        args.CurrentCharge += GetCharge(ent.AsNullable());
        args.MaxCharge += ent.Comp.MaxCharge;
    }

    private void OnRefreshChargeRate(Entity<BatterySelfRechargerComponent> ent, ref RefreshChargeRateEvent args)
    {
        TrackRecharger(ent.Owner, ent.Comp);

        if (_timing.CurTime < ent.Comp.NextAutoRecharge)
            return; // Still on cooldown

        args.NewChargeRate += ent.Comp.AutoRechargeRate;
    }

    public override void Update(float frameTime)
    {
        var curTime = _timing.CurTime;
        _updating = true;

        try
        {
            _rechargerRemovals.Clear();
            _batteryRemovals.Clear();

            // Update self-recharging cooldowns.
            foreach (var uid in _activeRechargers)
            {
                if (!_metaQuery.TryComp(uid, out var meta) || meta.EntityPaused)
                    continue;

                if (!_rechargerQuery.TryComp(uid, out var recharger) || !_batteryQuery.TryComp(uid, out var battery))
                {
                    _rechargerRemovals.Add(uid);
                    continue;
                }

                if (recharger.NextAutoRecharge == null)
                {
                    _rechargerRemovals.Add(uid);
                    continue;
                }

                if (curTime < recharger.NextAutoRecharge)
                    continue;

                // Goobstation
                if (recharger.CanEmp && _disabledQuery.HasComponent(uid))
                    continue;

                recharger.NextAutoRecharge = null; // Don't refresh every tick.
                Dirty(uid, recharger);
                RefreshChargeRate((uid, battery)); // Cooldown is over, apply the new recharge rate.
            }

            // Raise events when the battery is full or empty so that other systems can react and visuals can get updated.
            // This is not doing that many calculations, it only has to get the current charge and only raises events if something did change.
            // If this turns out to be too expensive and shows up on grafana consider updating it less often.
            foreach (var uid in _activeBatteries)
            {
                if (!_metaQuery.TryComp(uid, out var meta) || meta.EntityPaused)
                    continue;

                if (!_batteryQuery.TryComp(uid, out var battery))
                {
                    _batteryRemovals.Add(uid);
                    continue;
                }

                if (battery.ChargeRate == 0f)
                {
                    _batteryRemovals.Add(uid);
                    continue; // No need to check if it's constant.
                }

                UpdateState((uid, battery));
            }

            foreach (var uid in _rechargerRemovals)
                _activeRechargers.Remove(uid);

            _rechargerRemovals.Clear();

            foreach (var uid in _batteryRemovals)
                _activeBatteries.Remove(uid);

            _batteryRemovals.Clear();

            foreach (var (uid, active) in _pendingRechargerUpdates)
            {
                if (active)
                    _activeRechargers.Add(uid);
                else
                    _activeRechargers.Remove(uid);
            }

            _pendingRechargerUpdates.Clear();

            foreach (var (uid, active) in _pendingBatteryUpdates)
            {
                if (active)
                    _activeBatteries.Add(uid);
                else
                    _activeBatteries.Remove(uid);
            }

            _pendingBatteryUpdates.Clear();
        }
        finally
        {
            _updating = false;
        }
    }

    private void OnRechargerStartup(Entity<BatterySelfRechargerComponent> ent, ref ComponentStartup args)
    {
        // In case this component is added after the battery component.
        // Don't do this in case the battery is not net synced, because then the client would raise events overwriting the networked server state on spawn.
        if (ent.Comp.NetSyncEnabled)
            RefreshChargeRate(ent.Owner);

        TrackRecharger(ent.Owner, ent.Comp);
    }

    private void OnRechargerRemove(Entity<BatterySelfRechargerComponent> ent, ref ComponentRemove args)
    {
        // We use ComponentRemove to make sure this component no longer subscribes to the refresh event.
        RefreshChargeRate(ent.Owner);
        if (_updating)
            _pendingRechargerUpdates.Add((ent.Owner, false));
        else
            _activeRechargers.Remove(ent.Owner);
    }

    private void OnVisualsChargeChanged(Entity<BatteryVisualsComponent> ent, ref ChargeChangedEvent args)
    {
        // Update the appearance data for the charge rate.
        // We have a separate component for this to not duplicate the networking cost unless we actually use it.
        var state = BatteryChargingState.Constant;
        if (args.CurrentChargeRate > 0f)
            state = BatteryChargingState.Charging;
        else if (args.CurrentChargeRate < 0f)
            state = BatteryChargingState.Decharging;

        _appearance.SetData(ent.Owner, BatteryVisuals.Charging, state);
    }

    private void OnVisualsStateChanged(Entity<BatteryVisualsComponent> ent, ref BatteryStateChangedEvent args)
    {
        // Update the appearance data for the fill level (empty, full, in-between).
        // We have a separate component for this to not duplicate the networking cost unless we actually use it.
        _appearance.SetData(ent.Owner, BatteryVisuals.State, args.NewState);
    }
    // Goobstation
    public float GetChargeDifference(EntityUid uid, BatteryComponent? battery = null) // Debug
    {
        if (!Resolve(uid, ref battery))
            return 0;

        return (battery.MaxCharge - battery.LastCharge);
    }

    // WD EDIT START
    public bool TryGetBatteryComponent(EntityUid uid, [NotNullWhen(true)] out BatteryComponent? battery,
        [NotNullWhen(true)] out EntityUid? batteryUid)
    {
        if (TryComp(uid, out battery))
        {
            batteryUid = uid;
            return true;
        }

        if (!_containers.TryGetContainer(uid, "cell_slot", out var container)
            || container is not ContainerSlot slot)
        {
            battery = null;
            batteryUid = null;
            return false;
        }

        batteryUid = slot.ContainedEntity;

        if (batteryUid != null)
            return TryComp(batteryUid, out battery);

        battery = null;
        return false;
    }
    // WD EDIT END
}
