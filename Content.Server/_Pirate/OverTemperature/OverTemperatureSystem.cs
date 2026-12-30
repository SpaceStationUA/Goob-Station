using Content.Server._Pirate.PowerToggle;
using Content.Shared._Pirate.OverTemperature;
using Content.Shared.Damage.Systems;
using Content.Shared.Destructible;
using Content.Server.VendingMachines;
using Content.Shared.Examine;
using Content.Shared.Power;
using Content.Shared.Temperature;
using Content.Shared.Temperature.Components;
using Content.Shared.VendingMachines;
using Robust.Server.Audio;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.OverTemperature;

public sealed partial class OverTemperatureSystem : EntitySystem
{
    [Dependency] private readonly TogglePowerSystem _togglePower = default!;
    [Dependency] private readonly AppearanceSystem _appearance = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly AudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<OverTemperatureComponent, OnTemperatureChangeEvent>(OnTemperatureChange);
        SubscribeLocalEvent<OverTemperatureComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<OverTemperatureComponent, AttemptTogglePowerEvent>(OnTryTogglePower);
        SubscribeLocalEvent<OverTemperatureComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<OverTemperatureComponent, BreakageEventArgs>(OnVendingBroken);
        SubscribeLocalEvent<OverTemperatureComponent, DamageChangedEvent>(OnVendingRepaired,
            after: [typeof(VendingMachineSystem)]);
    }

    private void OnExamined(Entity<OverTemperatureComponent> entity, ref ExaminedEvent ev)
    {
        if (!ev.IsInDetailsRange)
            return;

        switch (entity.Comp.Status)
        {
            case OverTemperatureStatus.Okay:
                break;
            case OverTemperatureStatus.Over:
                if (TryComp<TemperatureDamageComponent>(entity, out var temperatureDamage) && temperatureDamage.Enabled)
                    ev.PushMarkup(Loc.GetString("overtemperature-examine-status-over"));
                break;
            case OverTemperatureStatus.Crit:
                if (entity.Comp.TemperatureThresholdEnabled)
                    ev.PushMarkup(Loc.GetString("overtemperature-examine-status-crit"));
                break;
        }
    }

    private void OnVendingBroken(Entity<OverTemperatureComponent> ent, ref BreakageEventArgs args)
    {
        if (HasComp<VendingMachineComponent>(ent) && TryComp<TemperatureDamageComponent>(ent, out var damage))
            damage.Enabled = false;
    }

    private void OnVendingRepaired(Entity<OverTemperatureComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased && TryComp<VendingMachineComponent>(ent, out var vending) && !vending.Broken
            && TryComp<TemperatureDamageComponent>(ent, out var damage))
            damage.Enabled = true;
    }

    private void OnTemperatureChange(Entity<OverTemperatureComponent> entity, ref OnTemperatureChangeEvent args)
    {
        var status = GetStatus(entity, args.CurrentTemperature);

        if (entity.Comp.TemperatureThresholdEnabled || TryComp<TemperatureDamageComponent>(entity, out var temperatureDamage) && temperatureDamage.Enabled)
            if (status != OverTemperatureStatus.Okay && _timing.CurTime > entity.Comp.NextAlertTime)
            {
                entity.Comp.NextAlertTime = _timing.CurTime + entity.Comp.IntervalAlertTime;

                if (Transform(entity).Anchored)
                    _audio.PlayPvs(status == OverTemperatureStatus.Crit ? entity.Comp.CritTemparatureAlertSound : entity.Comp.OverTemparatureAlertSound, entity);
            }

        if (entity.Comp.Status == status)
            return;

        entity.Comp.Status = status;

        if (HasComp<AppearanceComponent>(entity))
            _appearance.SetData(entity, OverTemperatureStatusInfo.Status, status);

        if (TryComp<TogglePowerComponent>(entity, out var toggler) && status == OverTemperatureStatus.Crit)
            _togglePower.SetPower((entity.Owner, toggler), false);
    }

    private void OnPowerChanged(Entity<OverTemperatureComponent> entity, ref PowerChangedEvent args)
    {
        // Repaired power wires can request power independently of the manual switch.
        if (args.Powered && entity.Comp.Status == OverTemperatureStatus.Crit && TryComp<TogglePowerComponent>(entity, out var toggler))
            _togglePower.SetPower((entity.Owner, toggler), false);
    }

    private void OnTryTogglePower(Entity<OverTemperatureComponent> entity, ref AttemptTogglePowerEvent args)
    {
        if (args.Powered && entity.Comp.Status == OverTemperatureStatus.Crit)
            args.Cancelled = true;
    }

    private OverTemperatureStatus GetStatus(Entity<OverTemperatureComponent> entity, float curTemp)
    {
        if (TryComp<TemperatureDamageComponent>(entity, out var tempDamage) && tempDamage.Enabled && curTemp > tempDamage.HeatDamageThreshold)
            return OverTemperatureStatus.Over;
        else if (entity.Comp.TemperatureThresholdEnabled && (curTemp > entity.Comp.OperationalTemperatureThreshold.Y
            || curTemp < entity.Comp.OperationalTemperatureThreshold.X))
            return OverTemperatureStatus.Crit;

        return OverTemperatureStatus.Okay;
    }
}
