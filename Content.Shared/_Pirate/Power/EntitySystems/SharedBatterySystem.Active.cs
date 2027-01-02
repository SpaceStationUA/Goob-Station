// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Power.Components;

namespace Content.Shared.Power.EntitySystems;

public abstract partial class SharedBatterySystem
{
    // Linear charge can only cross a boundary if the rate points away from the current limit.
    private readonly HashSet<Entity<BatteryComponent>> _activeBatteries = new();
    private readonly List<Entity<BatteryComponent>> _batteryUpdates = new();

    private static bool NeedsUpdate(BatteryComponent battery) =>
        battery.ChargeRate > 0f && battery.State != BatteryState.Full ||
        battery.ChargeRate < 0f && battery.State != BatteryState.Empty;

    private void TrackBattery(Entity<BatteryComponent> ent)
    {
        if (!_netManager.IsServer)
            return;

        if (!ent.Comp.Deleted && NeedsUpdate(ent.Comp))
            _activeBatteries.Add(ent);
        else
            _activeBatteries.Remove(ent);
    }

    private void OnBatteryRemoved(Entity<BatteryComponent> ent, ref ComponentRemove args)
    {
        _activeBatteries.Remove(ent);
    }

    private void UpdateActiveBatteries()
    {
        if (_activeBatteries.Count == 0)
            return;

        // State handlers can remove a cell or change its rate during this pass.
        _batteryUpdates.AddRange(_activeBatteries);
        try
        {
            foreach (var (uid, battery) in _batteryUpdates)
            {
                if (!battery.Deleted && NeedsUpdate(battery) && !Paused(uid))
                    UpdateState((uid, battery));
            }
        }
        finally
        {
            _batteryUpdates.Clear();
        }
    }
}
