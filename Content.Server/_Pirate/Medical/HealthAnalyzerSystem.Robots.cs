// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._EinsteinEngines.Silicon.Charge;
using Content.Server._EinsteinEngines.Silicon.DeadStartupButton;
using Content.Shared._EinsteinEngines.Silicon.DeadStartupButton;
using Content.Shared._Pirate.Medical;
using Content.Shared.Lock;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Silicons.Borgs.Components;

namespace Content.Server.Medical;

public sealed partial class HealthAnalyzerSystem
{
    [Dependency] private readonly SharedBatterySystem _robotBattery = default!;
    [Dependency] private readonly SiliconChargeSystem _siliconCharge = default!;
    [Dependency] private readonly DeadStartupButtonSystem _startup = default!;
    [Dependency] private readonly LockSystem _panelLock = default!;

    // Starlight #7819. IPCs use their internal battery, borgs use the removable cell.
    public RobotReading? GetRobotReading(EntityUid patient)
    {
        var borg = HasComp<BorgChassisComponent>(patient);
        if (!borg && !HasComp<DeadStartupButtonComponent>(patient))
            return null;

        int? percent = null;
        if (borg && _cell.TryGetBatteryFromSlot(patient, out var cell))
            percent = Percent(_robotBattery.GetChargeLevel(cell.Value.AsNullable()));
        else if (!borg && _siliconCharge.TryGetSiliconBattery(patient, out var battery, out var uid))
            percent = Percent(_robotBattery.GetChargeLevel((uid.Value, battery)));

        return new RobotReading(percent, borg && _panelLock.IsLocked(patient), !borg && _startup.CanRestart(patient));
    }

    private static int Percent(float fraction) => (int) MathF.Round(Math.Clamp(fraction, 0, 1) * 100);
}
