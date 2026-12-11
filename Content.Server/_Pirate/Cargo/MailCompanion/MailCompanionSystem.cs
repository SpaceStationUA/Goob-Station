// SPDX-License-Identifier: MIT
// Adapted from Starlight (see LICENSE-Starlight.txt).

using Content.Server._Pirate.ListeningPost.Components;
using Content.Server.DeviceNetwork.Components;
using Content.Server.DeviceNetwork.Systems;
using Content.Server.Medical.CrewMonitoring;
using Content.Server.Power.Components;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Cargo.MailCompanion;
using Content.Shared.Access.Systems;
using Content.Shared.Delivery;
using Content.Shared.DeviceNetwork.Components;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Medical.SuitSensor;
using Content.Shared.Medical.SuitSensors;
using Content.Shared.Popups;
using Content.Shared.PowerCell;
using Robust.Server.GameObjects;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Cargo.MailCompanion;

public sealed partial class MailCompanionSystem : EntitySystem
{
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly PowerCellSystem _cell = default!;
    [Dependency] private readonly CrewMonitoringServerSystem _crewServers = default!;
    [Dependency] private readonly DeviceNetworkSystem _network = default!;
    [Dependency] private readonly SharedIdCardSystem _ids = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedSuitSensorSystem _sensors = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly UserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<MailCompanionComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<MailCompanionComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<MailCompanionComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<DeliveryComponent, DeliveryOpenedEvent>(OnDeliveryOpened);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<MailCompanionComponent>();
        while (query.MoveNext(out var uid, out var companion))
        {
            if (companion.NextUpdate > now || companion.ExpiresAt == null && companion.CooldownEndsAt == null)
                continue;

            RefreshTracking((uid, companion));
        }
    }

    private void OnUiOpened(Entity<MailCompanionComponent> ent, ref BoundUIOpenedEvent args)
    {
        RefreshTracking(ent);
    }

    private void OnExamined(Entity<MailCompanionComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(ent.Comp.RecipientName is { } name
            ? Loc.GetString("mail-companion-examine-recipient", ("recipient", FormattedMessage.EscapeText(name)))
            : Loc.GetString("mail-companion-examine-empty"));
    }

    private void OnDeliveryOpened(Entity<DeliveryComponent> ent, ref DeliveryOpenedEvent args)
    {
        var query = EntityQueryEnumerator<MailCompanionComponent>();
        while (query.MoveNext(out var uid, out var companion))
        {
            if (companion.TrackedDelivery != ent.Owner)
                continue;

            ResetTracker((uid, companion), MailCompanionStatus.DeliveryOpened);
        }
    }

    private void OnAfterInteract(Entity<MailCompanionComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target ||
            !TryComp<DeliveryComponent>(target, out var delivery))
            return;

        args.Handled = true;
        if (!_cell.HasActivatableCharge(ent.Owner, args.User))
            return;

        // A second scan must not restart the one-minute tracking period.
        if (ent.Comp.ExpiresAt != null)
        {
            RefreshTracking(ent);
            if (ent.Comp.ExpiresAt != null)
            {
                _popup.PopupEntity(Loc.GetString("mail-companion-popup-active"), ent.Owner, args.User);
                return;
            }
        }

        if (ent.Comp.CooldownEndsAt is { } cooldown && cooldown > _timing.CurTime)
        {
            _popup.PopupEntity(Loc.GetString("mail-companion-popup-cooldown"), ent.Owner, args.User);
            return;
        }

        ent.Comp.LastUser = args.User;
        if (delivery.IsOpened)
        {
            ResetTracker(ent, MailCompanionStatus.DeliveryAlreadyOpened);
            return;
        }

        ent.Comp.CooldownEndsAt = null;
        ent.Comp.TrackedDelivery = target;
        ent.Comp.RecipientName = delivery.RecipientName;
        ent.Comp.TrackedTarget = null;
        ent.Comp.TrackedSensor = null;
        ent.Comp.ExpiresAt = null;

        var status = ResolveRecipient(ent, delivery, out var recipient);
        if (recipient != null)
        {
            ent.Comp.ExpiresAt = _timing.CurTime + ent.Comp.TrackingDuration;
            ent.Comp.NextUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        }

        UpdateUi(ent, status, recipient);
        _popup.PopupEntity(GetPopupForStatus(status, recipient?.Name), ent.Owner, args.User);
    }

    // Pirate's crew monitors no longer use DeviceNet sensor packets. Read the public,
    // live suit signal only when a local monitoring server covers both endpoints.
    private MailCompanionStatus ResolveRecipient(
        Entity<MailCompanionComponent> ent,
        DeliveryComponent delivery,
        out MailRecipient? recipient)
    {
        recipient = null;
        if (string.IsNullOrWhiteSpace(delivery.RecipientName) ||
            _station.GetOwningStation(ent.Owner) is not { } station ||
            delivery.RecipientStation is { } origin && origin != station)
            return MailCompanionStatus.RecipientUnavailable;

        if (ent.Comp.TrackedSensor is { } tracked)
        {
            if (!TryComp<SuitSensorComponent>(tracked, out var sensor) || sensor.User != ent.Comp.TrackedTarget)
                return MailCompanionStatus.RecipientUnavailable;

            return ReadSensor(ent, station, (tracked, sensor), out recipient);
        }

        var query = EntityQueryEnumerator<SuitSensorComponent>();
        var fallback = MailCompanionStatus.RecipientUnavailable;
        while (query.MoveNext(out var uid, out var sensor))
        {
            if (sensor.CommandTracker || sensor.Mode == SuitSensorMode.SensorOff ||
                sensor.User is not { } user || !_ids.TryFindIdCard(user, out var card) ||
                card.Comp.FullName != delivery.RecipientName)
                continue;

            var result = ReadSensor(ent, station, (uid, sensor), out recipient);
            if (recipient != null)
            {
                ent.Comp.TrackedTarget = user;
                ent.Comp.TrackedSensor = uid;
                return MailCompanionStatus.Tracking;
            }

            if (result == MailCompanionStatus.TrackingUnavailable)
                fallback = result;
        }

        return fallback;
    }

    private MailCompanionStatus ReadSensor(
        Entity<MailCompanionComponent> ent,
        EntityUid station,
        Entity<SuitSensorComponent> sensor,
        out MailRecipient? recipient)
    {
        recipient = null;
        if (sensor.Comp.CommandTracker ||
            sensor.Comp.User is not { } wearer ||
            _station.GetOwningStation(wearer) != station ||
            !HasCoverage(ent.Owner, wearer, station) ||
            _sensors.GetSensorState((sensor.Owner, sensor.Comp, null)) is not { } status ||
            status.Name != ent.Comp.RecipientName)
            return MailCompanionStatus.RecipientUnavailable;

        if (status.Mode == SuitSensorMode.SensorOff)
            return MailCompanionStatus.SensorsOff;

        if (!status.IsActive || status.Mode != SuitSensorMode.SensorCords || status.Coordinates is not { } coords)
            return MailCompanionStatus.TrackingUnavailable;

        recipient = new MailRecipient(status.SuitSensorUid, status.Name, status.Job, status.JobIcon, coords);
        return MailCompanionStatus.Tracking;
    }

    private bool HasCoverage(EntityUid scanner, EntityUid wearer, EntityUid station)
    {
        var query = EntityQueryEnumerator<CrewMonitoringServerComponent, WirelessNetworkComponent,
            ApcPowerReceiverComponent, DeviceNetworkComponent>();
        while (query.MoveNext(out var server, out _, out var wireless, out var power, out var device))
        {
            if (!power.Powered || HasComp<LongRangeCrewMonitoringServerComponent>(server) ||
                !_network.IsDeviceConnected(server, device) || _station.GetOwningStation(server) != station)
                continue;

            var xform = Transform(server);
            if (_crewServers.IsInWirelessRange(xform, Transform(scanner), wireless.Range) &&
                _crewServers.IsInWirelessRange(xform, Transform(wearer), wireless.Range))
                return true;
        }

        return false;
    }

    private void RefreshTracking(Entity<MailCompanionComponent> ent)
    {
        var now = _timing.CurTime;
        ent.Comp.NextUpdate = now + TimeSpan.FromSeconds(1);
        if (ent.Comp.CooldownEndsAt is { } cooldown)
        {
            if (cooldown <= now)
                ResetTracker(ent, MailCompanionStatus.Idle);
            else
                UpdateUi(ent, MailCompanionStatus.Cooldown);

            return;
        }

        if (ent.Comp.ExpiresAt is not { } expires)
        {
            UpdateUi(ent, ent.Comp.Status);
            return;
        }

        if (expires <= now)
        {
            ResetTracker(ent, MailCompanionStatus.Cooldown);
            return;
        }

        if (!TryComp<DeliveryComponent>(ent.Comp.TrackedDelivery, out var delivery) ||
            delivery.IsOpened || delivery.RecipientName != ent.Comp.RecipientName)
        {
            ResetTracker(ent, MailCompanionStatus.Expired);
            return;
        }

        var status = ResolveRecipient(ent, delivery, out var recipient);
        UpdateUi(ent, status, recipient);
    }

    private void ResetTracker(Entity<MailCompanionComponent> ent, MailCompanionStatus status)
    {
        ent.Comp.TrackedDelivery = null;
        ent.Comp.TrackedTarget = null;
        ent.Comp.TrackedSensor = null;
        ent.Comp.ExpiresAt = null;
        ent.Comp.CooldownEndsAt = status == MailCompanionStatus.Cooldown
            ? _timing.CurTime + ent.Comp.CooldownDuration
            : null;
        ent.Comp.RecipientName = null;
        if (ent.Comp.LastUser is { } user && Exists(user) && status != MailCompanionStatus.Idle)
            _popup.PopupEntity(GetPopupForStatus(status), ent.Owner, user);

        ent.Comp.LastUser = null;
        UpdateUi(ent, status);
    }

    private void UpdateUi(Entity<MailCompanionComponent> ent, MailCompanionStatus status, MailRecipient? recipient = null)
    {
        ent.Comp.Status = status;
        var visual = status == MailCompanionStatus.Tracking
            ? MailCompanionVisualState.Active
            : MailCompanionVisualState.Idle;
        _appearance.SetData(ent.Owner, MailCompanionVisuals.State, visual);

        if (!_ui.IsUiOpen(ent.Owner, MailCompanionUiKey.Key))
            return;

        var until = ent.Comp.ExpiresAt ?? ent.Comp.CooldownEndsAt ?? _timing.CurTime;
        var remaining = until > _timing.CurTime ? until - _timing.CurTime : TimeSpan.Zero;
        _ui.SetUiState(ent.Owner,
            MailCompanionUiKey.Key,
            new MailCompanionState(ent.Comp.RecipientName, status, remaining, recipient));
    }

    private string GetPopupForStatus(MailCompanionStatus status, string? name = null)
        => status switch
        {
            MailCompanionStatus.Tracking => Loc.GetString("mail-companion-popup-tracking-started", ("recipient", name!)),
            MailCompanionStatus.SensorsOff => Loc.GetString("mail-companion-popup-sensors-off"),
            MailCompanionStatus.TrackingUnavailable => Loc.GetString("mail-companion-popup-tracking-disabled"),
            MailCompanionStatus.Cooldown => Loc.GetString("mail-companion-popup-cooldown"),
            MailCompanionStatus.DeliveryOpened => Loc.GetString("mail-companion-popup-delivery-confirmed"),
            MailCompanionStatus.DeliveryAlreadyOpened => Loc.GetString("mail-companion-popup-delivery-opened-already"),
            MailCompanionStatus.Expired => Loc.GetString("mail-companion-popup-expired"),
            _ => Loc.GetString("mail-companion-popup-recipient-unavailable"),
        };
}
