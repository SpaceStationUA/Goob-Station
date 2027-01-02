// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Power.Components;

namespace Content.Shared.Power.EntitySystems;

public abstract partial class SharedBatterySystem
{
    // Linear charge can only cross a boundary if the rate points away from the current limit.
    private readonly HashSet<Entity<BatteryComponent>> _activeBatteries = new();
    private readonly List<Entity<BatteryComponent>> _batteryUpdates = new();
    private bool _batteryUpdatesDirty;

    private static bool NeedsUpdate(BatteryComponent battery) =>
        battery.ChargeRate > 0f && battery.State != BatteryState.Full ||
        battery.ChargeRate < 0f && battery.State != BatteryState.Empty;

    private void TrackBattery(Entity<BatteryComponent> ent)
    {
        if (!_netManager.IsServer)
            return;

        _batteryUpdatesDirty |= !ent.Comp.Deleted && NeedsUpdate(ent.Comp)
            ? _activeBatteries.Add(ent)
            : _activeBatteries.Remove(ent);
    }

    private void OnBatteryRemoved(Entity<BatteryComponent> ent, ref ComponentRemove args)
    {
        _batteryUpdatesDirty |= _activeBatteries.Remove(ent);
    }

    private void UpdateActiveBatteries()
    {
        // A state handler can remove a cell or change its rate. Rebuild the snapshot between passes.
        if (_batteryUpdatesDirty)
        {
            _batteryUpdates.Clear();
            _batteryUpdates.AddRange(_activeBatteries);
            _batteryUpdatesDirty = false;
        }

        foreach (var (uid, battery) in _batteryUpdates)
        {
            if (!battery.Deleted && NeedsUpdate(battery) && !Paused(uid))
                UpdateState((uid, battery));
        }
    }
}
