// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Chat.Systems;
using Content.Server.AlertLevel;
using Content.Server.Communications;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Screens;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Communications;
using Content.Shared.Database;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;

namespace Content.Server._Pirate.Screens;

[RegisterComponent]
public sealed partial class StationDisplaysComponent : Component
{
    public DisplaySettings Settings = new();
}

/// <summary>
/// Command settings belong to one station. Shuttle timing stays on the existing
/// screen network so arrivals, transit and recall retain their own countdowns.
/// </summary>
public sealed class StatusDisplaySystem : EntitySystem
{
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly ISharedAdminLogManager _log = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly PirateChatFilterSystem _filter = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AlertLevelChangedEvent>(OnAlertChanged);
        SubscribeLocalEvent<StatusDisplayComponent, MapInitEvent>(OnScreenInit);
        SubscribeLocalEvent<CommunicationsConsoleComponent, ComponentStartup>(OnConsoleInit);
        Subs.BuiEvents<CommunicationsConsoleComponent>(CommunicationsConsoleUiKey.Key,
            subs => subs.Event<StatusDisplayConfigurationMessage>(OnConfiguration));
    }

    private void OnConsoleInit(Entity<CommunicationsConsoleComponent> ent, ref ComponentStartup args)
    {
        if (ent.Comp.Global || !ent.Comp.CanShuttle)
            return;

        var controller = EnsureComp<StatusDisplayControllerComponent>(ent);
        if (TryComp<StationDisplaysComponent>(_stations.GetOwningStation(ent), out var station))
        {
            controller.Settings = station.Settings;
            Dirty(ent, controller);
        }
    }

    private void OnScreenInit(Entity<StatusDisplayComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.Arrivals || _stations.GetOwningStation(ent) is not { } station)
            return;

        if (TryComp<StationDisplaysComponent>(station, out var screens))
            ent.Comp.Settings = screens.Settings;
        if (TryComp<AlertLevelComponent>(station, out var alert))
            ent.Comp.AlertLevel = alert.CurrentLevel;

        Dirty(ent);
    }

    private void OnAlertChanged(AlertLevelChangedEvent args)
    {
        var query = EntityQueryEnumerator<StatusDisplayComponent>();
        while (query.MoveNext(out var uid, out var screen))
        {
            if (screen.Arrivals || _stations.GetOwningStation(uid) != args.Station)
                continue;

            screen.AlertLevel = args.AlertLevel;
            Dirty(uid, screen);
        }
    }

    private void OnConfiguration(Entity<CommunicationsConsoleComponent> ent, ref StatusDisplayConfigurationMessage args)
        => Configure(ent.Owner, args.Actor, args.Settings);

    public void Broadcast(EntityUid console, EntityUid actor, string message)
    {
        if (message == null || message.Length > 2 * DisplaySettings.LineLimit + 2 ||
            !TryComp<StatusDisplayControllerComponent>(console, out var controller))
            return;

        var rows = message.Replace("\r", "").Split('\n', 2);
        var settings = controller.Settings with
        {
            Content = StatusDisplayContent.Text,
            Line1 = rows[0],
            Line2 = rows.Length == 2 ? rows[1] : string.Empty,
        };
        Configure(console, actor, settings);
    }

    private void Configure(EntityUid console, EntityUid actor, DisplaySettings settings)
    {
        if (!HasComp<StatusDisplayControllerComponent>(console) || !_power.IsPowered(console) ||
            _stations.GetOwningStation(console) is not { } station)
            return;

        if (!_access.IsAllowed(actor, console))
        {
            _popup.PopupEntity(Loc.GetString("comms-console-permission-denied"), console, actor);
            return;
        }

        if (settings == null || !settings.Valid())
        {
            _popup.PopupEntity(Loc.GetString("status-display-invalid", ("limit", DisplaySettings.LineLimit)), console, actor);
            return;
        }

        if (_filter.Reject(actor, settings.Line1) || _filter.Reject(actor, settings.Line2))
            return;

        var displays = EnsureComp<StationDisplaysComponent>(station);
        displays.Settings = settings;
        var screens = EntityQueryEnumerator<StatusDisplayComponent>();
        while (screens.MoveNext(out var uid, out var screen))
        {
            if (screen.Arrivals || _stations.GetOwningStation(uid) != station)
                continue;

            screen.Settings = settings;
            Dirty(uid, screen);
        }

        var controllers = EntityQueryEnumerator<StatusDisplayControllerComponent>();
        while (controllers.MoveNext(out var uid, out var controller))
        {
            if (_stations.GetOwningStation(uid) != station)
                continue;

            controller.Settings = settings;
            Dirty(uid, controller);
        }

        _log.Add(LogType.DeviceNetwork, LogImpact.Low,
            $"{ToPrettyString(actor):player} set {ToPrettyString(station)} displays to {settings.Content}, border {settings.ShowAlertBorder}, text {settings.Line1} / {settings.Line2}");
    }
}
