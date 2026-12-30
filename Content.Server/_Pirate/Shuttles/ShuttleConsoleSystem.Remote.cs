// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Power.EntitySystems;
using Content.Server.Shuttles.Components;
using Content.Shared._Pirate.Shuttles.BUIStates;
using Content.Shared.Access.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Shuttles.BUIStates;
using Content.Shared.Shuttles.Components;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleConsoleSystem
{
    [Dependency] private readonly AccessReaderSystem _accessReader = default!;

    private static readonly ProtoId<TagPrototype> LinkableDroneTag = "DroneShuttleLinkable";
    private const string Transmitter = "ShuttleDroneTransmitter";
    private const string Receiver = "ShuttleDroneReceiver";

    private void InitializeRemoteHelms()
    {
        SubscribeLocalEvent<ShuttleConsoleComponent, LinkAttemptEvent>(OnHelmLinkAttempt);
        SubscribeLocalEvent<DroneConsoleComponent, PortDisconnectedEvent>(OnHelmDisconnected);
        SubscribeLocalEvent<DroneConsoleComponent, BoundUserInterfaceMessageAttempt>(OnRemoteCommand);
    }

    private bool IsLinkedRemote(EntityUid uid) =>
        HasComp<DroneConsoleComponent>(uid) && _tags.HasTag(uid, LinkableDroneTag);

    private void OnHelmLinkAttempt(EntityUid uid, ShuttleConsoleComponent component, LinkAttemptEvent args)
    {
        if (args.SourcePort != Transmitter && args.SinkPort != Receiver)
            return;

        // Leave the four general-purpose signal outputs available. A pilot can select exactly one helm.
        if (args.SourcePort != Transmitter || args.SinkPort != Receiver || args.Source == args.Sink ||
            !IsLinkedRemote(args.Source) || !HasComp<ShuttleConsoleComponent>(args.Sink) ||
            HasComp<DroneConsoleComponent>(args.Sink) || !Transform(args.Source).Anchored ||
            !Transform(args.Sink).Anchored || _deviceLink.GetLinkedSinks(args.Source, Transmitter).Count != 0)
            args.Cancel();
    }

    private void OnHelmDisconnected(EntityUid uid, DroneConsoleComponent component, PortDisconnectedEvent args)
    {
        // PortDisconnectedEvent is sent before removing the port. Never look the target up again here.
        if (args.Port != Transmitter)
            return;

        component.Entity = null;
        _ui.CloseUi(uid, ShuttleConsoleUiKey.Key);
    }

    private EntityUid? GetLinkedHelm(EntityUid uid)
    {
        if (_deviceLink.GetSingleLinkedSink(uid, Transmitter, Receiver) is not { } helm || uid == helm ||
            !HasComp<ShuttleConsoleComponent>(helm) || HasComp<DroneConsoleComponent>(helm) ||
            !Transform(uid).Anchored || !this.IsPowered(uid, EntityManager) ||
            !Transform(helm).Anchored || !this.IsPowered(helm, EntityManager) || Transform(helm).GridUid is not { } grid)
            return null;

        // The range limit is for pairing. FTL and transfers to another deck must keep the link.
        var root = _shuttle.ResolveFTLShuttle(grid);
        if (!TryComp<ShuttleComponent>(root, out var shuttle) || !shuttle.Enabled || HasComp<PreventPilotComponent>(root))
            return null;

        return helm;
    }

    private bool CanOpenRemote(EntityUid uid, EntityUid user)
    {
        if (!IsLinkedRemote(uid))
            return true;

        if (GetLinkedHelm(uid) is not { } helm || Transform(helm).GridUid is not { } grid ||
            !_tags.HasTag(user, CanPilotTag))
        {
            _popup.PopupEntity(Loc.GetString("shuttle-drone-unavailable"), uid, user);
            return false;
        }

        if (!_accessReader.CheckAccess(user, uid, false) || !_accessReader.IsAllowed(user, helm))
        {
            _popup.PopupEntity(Loc.GetString("shuttle-drone-no-access"), uid, user);
            return false;
        }

        if (HasOtherPilot(_shuttle.ResolveFTLShuttle(grid), user))
        {
            _popup.PopupEntity(Loc.GetString("shuttle-drone-in-use"), uid, user);
            return false;
        }

        return true;
    }

    private bool HasOtherPilot(EntityUid root, EntityUid user)
    {
        var query = EntityQueryEnumerator<PilotComponent>();
        while (query.MoveNext(out var pilot, out var component))
        {
            if (user == pilot || component.Console is not { } console)
                continue;

            var helm = TryComp<DroneConsoleComponent>(console, out var drone) ? drone.Entity : console;
            if (TryComp<TransformComponent>(helm, out var transform) && transform.GridUid is { } grid &&
                _shuttle.ResolveFTLShuttle(grid) == root)
                return true;
        }

        return false;
    }

    private bool CanContinueRemoteFlight(EntityUid uid, EntityUid user)
    {
        if (!TryComp<DroneConsoleComponent>(uid, out var drone) || !_tags.HasTag(uid, LinkableDroneTag))
            return true;

        // A local pilot taking the controls, losing either ID or replacing the helm ends this session.
        return drone.Entity is { } helm && GetLinkedHelm(uid) == helm &&
               _ui.IsUiOpen(uid, ShuttleConsoleUiKey.Key, user) &&
               _accessReader.CheckAccess(user, uid, false) && _accessReader.CheckAccess(user, helm, false) &&
               Transform(helm).GridUid is { } grid && !HasOtherPilot(_shuttle.ResolveFTLShuttle(grid), user);
    }

    /// <summary>Use the helm's radar only while this viewer is actually piloting through the remote.</summary>
    public EntityUid? GetRemoteRadarSource(EntityUid console, EntityUid? viewer)
    {
        if (!IsLinkedRemote(console))
            return console;

        if (viewer is not { } user || !TryComp<PilotComponent>(user, out var pilot) ||
            pilot.Console != console || !CanContinueRemoteFlight(console, user))
            return null;

        return Comp<DroneConsoleComponent>(console).Entity;
    }

    private void OnRemoteCommand(Entity<DroneConsoleComponent> ent, ref BoundUserInterfaceMessageAttempt args)
    {
        if (args.UiKey is not ShuttleConsoleUiKey.Key || !IsLinkedRemote(ent))
            return;

        // Opening runs before AfterActivatableUIOpenEvent assigns the pilot.
        if (args.Message is OpenBoundInterfaceMessage)
        {
            if (!CanOpenRemote(ent, args.Actor))
                args.Cancel();
            return;
        }

        if (!TryComp<PilotComponent>(args.Actor, out var pilot) || pilot.Console != ent.Owner ||
            !CanContinueRemoteFlight(ent, args.Actor))
            args.Cancel();
    }

    private void UpdateLinkedRemotes(EntityUid helm, ref DockingInterfaceState? docks, ref DockingPortStates? ports)
    {
        if (!TryComp<DeviceLinkSinkComponent>(helm, out var sink))
            return;

        foreach (var uid in sink.LinkedSources)
        {
            if (TryComp<DroneConsoleComponent>(uid, out var drone) && drone.Entity == helm)
                UpdateState(uid, ref docks, ref ports);
        }
    }

    private void StopRemoteHelms(EntityUid uid)
    {
        if (IsLinkedRemote(uid))
            _ui.CloseUi(uid, ShuttleConsoleUiKey.Key);

        if (!TryComp<DeviceLinkSinkComponent>(uid, out var sink))
            return;

        foreach (var remote in sink.LinkedSources)
        {
            if (TryComp<DroneConsoleComponent>(remote, out var drone) && drone.Entity == uid)
                _ui.CloseUi(remote, ShuttleConsoleUiKey.Key);
        }
    }

    private void DisconnectRemoteHelms(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        // Moving an already paired helm to another hull must not transfer control.
        if (IsLinkedRemote(uid))
        {
            foreach (var target in _deviceLink.GetLinkedSinks(uid, Transmitter))
                _deviceLink.RemoveSinkFromSource(uid, target);
        }

        if (!TryComp<DeviceLinkSinkComponent>(uid, out var sink))
            return;

        foreach (var remote in sink.LinkedSources.ToArray())
        {
            if (IsLinkedRemote(remote))
                _deviceLink.RemoveSinkFromSource(remote, uid);
        }
    }
}
