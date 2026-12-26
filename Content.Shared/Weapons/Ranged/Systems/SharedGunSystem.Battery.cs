// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Damage;
using Content.Shared.Damage.Events;
using Content.Shared.Examine;
using Content.Shared.Projectiles;
using Content.Shared.Power;
using Content.Shared.PowerCell;
using Content.Shared.Weapons.Hitscan.Components;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Shared.Weapons.Ranged.Systems;

public abstract partial class SharedGunSystem
{
    private readonly HashSet<EntityUid> _activeBatteryAmmo = new();
    private readonly List<EntityUid> _batteryAmmoRemovals = new();
    private EntityQuery<BatteryAmmoProviderComponent> _batteryAmmoQuery;
    private EntityQuery<MetaDataComponent> _batteryAmmoMetaQuery;

    protected virtual void InitializeBattery()
    {
        _batteryAmmoQuery = GetEntityQuery<BatteryAmmoProviderComponent>();
        _batteryAmmoMetaQuery = GetEntityQuery<MetaDataComponent>();

        SubscribeLocalEvent<BatteryAmmoProviderComponent, ComponentStartup>(OnBatteryStartup);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, AfterAutoHandleStateEvent>(OnAfterAutoHandleState);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, ComponentRemove>(OnBatteryAmmoRemove);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, TakeAmmoEvent>(OnBatteryTakeAmmo);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, GetAmmoCountEvent>(OnBatteryAmmoCount);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, ExaminedEvent>(OnBatteryExamine);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, DamageExamineEvent>(OnBatteryDamageExamine);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, PowerCellChangedEvent>(OnPowerCellChanged);
        SubscribeLocalEvent<BatteryAmmoProviderComponent, ChargeChangedEvent>(OnChargeChanged);
    }

    private void TrackBatteryAmmo(EntityUid uid, BatteryAmmoProviderComponent provider)
    {
        if (provider.NextUpdate != null)
            _activeBatteryAmmo.Add(uid);
        else
            _activeBatteryAmmo.Remove(uid);
    }

    private void OnBatteryAmmoRemove(Entity<BatteryAmmoProviderComponent> ent, ref ComponentRemove args)
    {
        _activeBatteryAmmo.Remove(ent.Owner);
    }

    private void OnBatteryExamine(Entity<BatteryAmmoProviderComponent> ent, ref ExaminedEvent args)
    {
        args.PushMarkup(Loc.GetString("gun-battery-examine", ("color", AmmoExamineColor), ("count", ent.Comp.Shots)));
    }

    private void OnBatteryDamageExamine(Entity<BatteryAmmoProviderComponent> ent, ref DamageExamineEvent args)
    {
        var proto = ProtoManager.Index<EntityPrototype>(ent.Comp.Prototype);
        DamageSpecifier? damageSpec = null;
        var damageType = string.Empty;

        if (proto.TryGetComponent<ProjectileComponent>(out var projectileComp, Factory))
        {
            if (!projectileComp.Damage.Empty)
            {
                damageType = Loc.GetString("damage-projectile");
                damageSpec = projectileComp.Damage * Damageable.UniversalProjectileDamageModifier;
            }
        }
        else if (proto.TryGetComponent<HitscanBasicDamageComponent>(out var hitscanComp, Factory))
        {
            if (!hitscanComp.Damage.Empty)
            {
                damageType = Loc.GetString("damage-hitscan");
                damageSpec = hitscanComp.Damage * Damageable.UniversalHitscanDamageModifier;
            }
        }
        if (damageSpec == null)
            return;

        _damageExamine.AddDamageExamine(args.Message, Damageable.ApplyUniversalAllModifiers(damageSpec), damageType);
    }

    private void OnBatteryTakeAmmo(Entity<BatteryAmmoProviderComponent> ent, ref TakeAmmoEvent args)
    {
        // Pirate: a multi-magazine provider can scale the cell's effective fire cost.
        var multiplier = Math.Max(args.FireCostMultiplier, float.Epsilon);
        var shots = Math.Min(args.Shots, (int) (ent.Comp.ShotsFloat / multiplier));

        if (shots == 0)
            return;

        if (args.SpawnProjectiles)
        {
            for (var i = 0; i < shots; i++)
                args.Ammo.Add(GetShootable(ent, args.Coordinates));
        }

        TakeCharge(ent, shots * multiplier);
    }

    private void OnBatteryAmmoCount(Entity<BatteryAmmoProviderComponent> ent, ref GetAmmoCountEvent args)
    {
        // Pirate: report shots at the caller's effective fire cost.
        var multiplier = Math.Max(args.FireCostMultiplier, float.Epsilon);
        args.Count = (int) (ent.Comp.ShotsFloat / multiplier);
        args.Capacity = (int) (ent.Comp.CapacityFloat / multiplier);
    }

    /// <summary>
    /// Use up the required amount of battery charge for firing.
    /// </summary>
    public void TakeCharge(Entity<BatteryAmmoProviderComponent> ent, float shots = 1f) // Pirate: fractional cost.
    {
        // Take charge from either the BatteryComponent or PowerCellSlotComponent.
        var ev = new ChangeChargeEvent(-ent.Comp.FireCost * shots);
        RaiseLocalEvent(ent, ref ev);
        // UpdateShots is already called by the resulting ChargeChangedEvent
    }

    private (EntityUid? Entity, IShootable) GetShootable(BatteryAmmoProviderComponent component, EntityCoordinates coordinates)
    {

        var ent = PredictedSpawnAtPosition(component.Prototype, coordinates); // Trauma - predicted
        return (ent, EnsureShootable(ent));
    }

    public void UpdateShots(Entity<BatteryAmmoProviderComponent> ent)
    {
        var oldShots = ent.Comp.ShotsFloat;
        var oldCapacity = ent.Comp.CapacityFloat;
        var (newShots, newCapacity) = GetShotsFloat(ent);
        var capacityDelta = newCapacity > 0f ? Math.Abs(oldCapacity - newCapacity) : 0f;

        // Only dirty if necessary.
        if (Math.Abs(oldShots - newShots) + capacityDelta < 0.0001f)
            return;

        ent.Comp.Shots = (int) newShots;
        if ((int) newCapacity > 0) // Don't make the capacity 0 when removing a power cell as this will make it be visualized as full instead of empty.
        {
            ent.Comp.Capacity = (int) newCapacity;
        }

        // Pirate: retain the last usable capacity while a removable cell is absent.
        if (newCapacity > 0f)
            ent.Comp.CapacityFloat = newCapacity;

        // Keep integer values authoritative for visuals while retaining fractional
        // values for charge prediction and ammo-counter calculations.
        ent.Comp.ShotsFloat = newShots;

        // Update the ammo counter predictively if the change was predicted. On the server this does nothing.
        UpdateAmmoCount(ent.Owner);

        Dirty(ent); // Dirtying will update the client's ammo counter in an AfterAutoHandleStateEvent subscription in case it was not predicted.

        if (!TryComp<AppearanceComponent>(ent, out var appearance))
            return;

        // Update the visuals.
        Appearance.SetData(ent.Owner, AmmoVisuals.HasAmmo, ent.Comp.Shots != 0, appearance);
        Appearance.SetData(ent.Owner, AmmoVisuals.IsFull, ent.Comp.Shots == ent.Comp.Capacity, appearance);
        Appearance.SetData(ent.Owner, AmmoVisuals.AmmoCount, ent.Comp.Shots, appearance);
        if (ent.Comp.Capacity > 0) // Don't make the capacity 0 when removing a power cell as this will make it be visualized as full instead of empty.
            Appearance.SetData(ent.Owner, AmmoVisuals.AmmoMax, ent.Comp.Capacity, appearance);
    }

    // For server side changes the client's ammo counter needs to be updated as well.
    private void OnAfterAutoHandleState(Entity<BatteryAmmoProviderComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        UpdateAmmoCount(ent); // Need to have prediction set to true because the state is applied repeatedly while prediction is running.
        TrackBatteryAmmo(ent.Owner, ent.Comp);
    }

    // For when a power cell gets inserted or removed.
    private void OnPowerCellChanged(Entity<BatteryAmmoProviderComponent> ent, ref PowerCellChangedEvent args)
    {
        UpdateShots(ent);
    }

    // If the entity is has a PowerCellSlotComponent then this event is relayed from the power cell to the slot entity.
    private void OnChargeChanged(Entity<BatteryAmmoProviderComponent> ent, ref ChargeChangedEvent args)
    {
        // Update the visuals and charge counter UI.
        UpdateShots(ent);
        // Queue the update for when the autorecharge reaches enough charge for another shot.
        UpdateNextUpdate(ent, args.CurrentCharge, args.MaxCharge, args.CurrentChargeRate);
    }

    private void UpdateNextUpdate(Entity<BatteryAmmoProviderComponent> ent, float currentCharge, float maxCharge, float currentChargeRate)
    {
        // Don't queue any updates if charge is constant.
        ent.Comp.NextUpdate = null;
        // ETA of the next full charge.
        if (currentChargeRate > 0f && currentCharge != maxCharge)
        {
            ent.Comp.NextUpdate = Timing.CurTime + TimeSpan.FromSeconds((ent.Comp.FireCost - (currentCharge % ent.Comp.FireCost)) / currentChargeRate);
            ent.Comp.ChargeTime = TimeSpan.FromSeconds(ent.Comp.FireCost / currentChargeRate);
        }
        else if (currentChargeRate < 0f && currentCharge != 0f)
        {
            ent.Comp.NextUpdate = Timing.CurTime + TimeSpan.FromSeconds(-(currentCharge % ent.Comp.FireCost) / currentChargeRate);
            ent.Comp.ChargeTime = TimeSpan.FromSeconds(-ent.Comp.FireCost / currentChargeRate);
        }
        TrackBatteryAmmo(ent.Owner, ent.Comp);
        Dirty(ent);
    }

    // Shots are only chached, not a DataField, so we need to refresh this when the game is loaded.
    private void OnBatteryStartup(Entity<BatteryAmmoProviderComponent> ent, ref ComponentStartup args)
    {
        if (_netManager.IsClient && !IsClientSide(ent.Owner))
            return; // Don't overwrite the server state in cases where the battery is not predicted.

        UpdateShots(ent);
        TrackBatteryAmmo(ent.Owner, ent.Comp);
    }

    /// <summary>
    /// Gets the current and maximum amount of shots from this entity's battery.
    /// This works for BatteryComponent and PowercellSlotComponent.
    /// </summary>
    public (int, int) GetShots(Entity<BatteryAmmoProviderComponent> ent)
    {
        var (current, maximum) = GetShotsFloat(ent);
        return ((int) current, (int) maximum);
    }

    private (float, float) GetShotsFloat(Entity<BatteryAmmoProviderComponent> ent)
    {
        var ev = new GetChargeEvent();
        RaiseLocalEvent(ent, ref ev);
        var currentShots = ev.CurrentCharge / ent.Comp.FireCost;
        var maxShots = ev.MaxCharge / ent.Comp.FireCost;

        return (currentShots, maxShots);
    }

    /// <summary>
    /// Update loop for refreshing the ammo counter for charging/draining batteries.
    /// </summary>
    private void UpdateBattery(float frameTime)
    {
        if (_activeBatteryAmmo.Count == 0)
            return;

        var curTime = Timing.CurTime;
        _batteryAmmoRemovals.Clear();

        foreach (var uid in _activeBatteryAmmo)
        {
            if (!_batteryAmmoMetaQuery.TryComp(uid, out var meta) || meta.EntityPaused)
                continue;

            if (!_batteryAmmoQuery.TryComp(uid, out var provider) || provider.NextUpdate == null)
            {
                _batteryAmmoRemovals.Add(uid);
                continue;
            }

            if (curTime < provider.NextUpdate)
                continue;

            UpdateShots((uid, provider));
            provider.NextUpdate += provider.ChargeTime; // Queue another update for when we reach the next full charge.
            Dirty(uid, provider);
            // TODO: Stop updating when full or empty.
        }

        foreach (var uid in _batteryAmmoRemovals)
            _activeBatteryAmmo.Remove(uid);

        _batteryAmmoRemovals.Clear();
    }
}
