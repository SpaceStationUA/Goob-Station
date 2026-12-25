// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.UserInterface;
using Robust.Server.GameObjects;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateQuantumConsoleSystem : EntitySystem
{
    [Dependency] private readonly UserInterfaceSystem _ui = default!;
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly PirateBitrunningSystem _bitrunning = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly PirateBitrunningLinkSystem _links = default!;

    private const PirateQuantumConsoleUiKey Key = PirateQuantumConsoleUiKey.Key;
    private static readonly Vector2i[] Neighbours = [Vector2i.Up, Vector2i.Down, Vector2i.Left, Vector2i.Right];
    private readonly Dictionary<(EntityUid Grid, Vector2i? Tile), Entity<PirateQuantumServerComponent>> _servers = new();
    private bool _healthChanged;
    private TimeSpan _nextHealthUpdate;

    public override void Initialize()
    {
        base.Initialize();
        InitializeUpgrades();
        InitializeCameras();
        SubscribeLocalEvent<PirateQuantumConsoleComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, MapInitEvent>(OnConsoleMapInit);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, ComponentShutdown>(OnConsoleShutdown);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, MoveEvent>(OnConsoleMoved);
        SubscribeLocalEvent<PirateQuantumConsoleComponent, ActivatableUIOpenAttemptEvent>(OnUiOpenAttempt);
        SubscribeLocalEvent<PirateQuantumServerComponent, MapInitEvent>(OnServerMapInit);
        SubscribeLocalEvent<PirateQuantumServerComponent, ComponentShutdown>(OnServerShutdown);
        SubscribeLocalEvent<PirateQuantumServerComponent, PowerChangedEvent>(OnServerPowerChanged);
        SubscribeLocalEvent<PirateQuantumServerComponent, MoveEvent>(OnServerMoved);
        SubscribeLocalEvent<PirateQuantumAvatarHealthChangedEvent>(OnAvatarDamaged);
        SubscribeLocalEvent<PirateQuantumConsoleUpdateEvent>(OnConsoleUpdateRequest);
        Subs.BuiEvents<PirateQuantumConsoleComponent>(Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<BoundUIClosedEvent>(OnClosed);
            subs.Event<PirateQuantumConsoleSetDomainMessage>(OnSetDomain);
            subs.Event<PirateQuantumConsoleStopDomainMessage>(OnStopDomain);
            subs.Event<PirateQuantumConsoleRandomizeMessage>(OnRandomizeDomain);
            subs.Event<PirateQuantumConsoleBroadcastMessage>(OnToggleBroadcast);
            subs.Event<PirateQuantumConsoleRefreshMessage>(OnRefresh);
            subs.Event<PirateQuantumWatchMessage>(OnWatch);
        });
    }

    private void OnUiOpenAttempt(Entity<PirateQuantumConsoleComponent> ent, ref ActivatableUIOpenAttemptEvent args)
    {
        if (args.Cancelled || ent.Comp.Connected)
            return;

        args.Cancel();
        if (!args.Silent)
            _popup.PopupClient(Loc.GetString("pirate-quantum-console-no-server"), ent.Owner, args.User, PopupType.MediumCaution);
    }

    private void OnPowerChanged(Entity<PirateQuantumConsoleComponent> ent, ref PowerChangedEvent args)
    {
        if (!args.Powered)
        {
            _ui.CloseUi(ent.Owner, Key);
            StopDomain(ent);
        }
        else
            UpdateConnection(ent);
    }

    private void OnConsoleMapInit(Entity<PirateQuantumConsoleComponent> ent, ref MapInitEvent args)
        => UpdateConnection(ent);

    private void OnConsoleShutdown(Entity<PirateQuantumConsoleComponent> ent, ref ComponentShutdown args)
    {
        StopDomain(ent);
        StopMonitor(ent.Owner);
    }

    private void OnConsoleMoved(Entity<PirateQuantumConsoleComponent> ent, ref MoveEvent args)
    {
        if (LifeStage(ent) != EntityLifeStage.MapInitialized || !PirateBitrunningLinkSystem.ChangedTile(args))
            return;

        StopDomain(ent);
        _ui.CloseUi(ent.Owner, Key);
        UpdateConnection(ent);
    }

    private void OnServerMapInit(Entity<PirateQuantumServerComponent> ent, ref MapInitEvent args)
        => UpdateAllConnections();

    private void OnServerShutdown(Entity<PirateQuantumServerComponent> ent, ref ComponentShutdown args)
        => UpdateAllConnections(ent.Owner);

    private void OnServerPowerChanged(Entity<PirateQuantumServerComponent> ent, ref PowerChangedEvent args)
        => UpdateAllConnections();

    private void OnServerMoved(Entity<PirateQuantumServerComponent> ent, ref MoveEvent args)
    {
        if (LifeStage(ent) == EntityLifeStage.MapInitialized && PirateBitrunningLinkSystem.ChangedTile(args))
        {
            _links.InvalidateForges();
            UpdateAllConnections();
        }
    }

    private void UpdateAllConnections(EntityUid? shuttingDown = null)
    {
        // Index the best server at each console position. Broadcast monitors can be anywhere on the same grid.
        _servers.Clear();
        var servers = AllEntityQuery<PirateQuantumServerComponent, TransformComponent>();
        while (servers.MoveNext(out var server, out var parts, out var xform))
        {
            if (server == shuttingDown || xform.GridUid is not { } grid || TerminatingOrDeleted(server) ||
                EntityManager.IsQueuedForDeletion(server) || !this.IsPowered(server, EntityManager))
                continue;

            RegisterServer((grid, null), (server, parts));
            var tile = _transform.GetGridOrMapTilePosition(server, xform);
            foreach (var offset in Neighbours)
                RegisterServer((grid, tile + offset), (server, parts));
        }

        var query = AllEntityQuery<PirateQuantumConsoleComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!TerminatingOrDeleted(uid))
                UpdateConnection((uid, comp), shuttingDown);
        }
    }

    private void RegisterServer((EntityUid Grid, Vector2i? Tile) position, Entity<PirateQuantumServerComponent> server)
    {
        if (!_servers.TryGetValue(position, out var other) || Rating(server.Comp) > Rating(other.Comp))
            _servers[position] = server;
    }

    private void UpdateConnection(Entity<PirateQuantumConsoleComponent> ent, EntityUid? shuttingDown = null)
    {
        var xform = Transform(ent);
        Vector2i? tile = ent.Comp.Monitor ? null : _transform.GetGridOrMapTilePosition(ent.Owner, xform);
        EntityUid? selected = xform.GridUid is { } grid && _servers.TryGetValue((grid, tile), out var server)
            ? server.Owner : null;
        if (ent.Comp.Server == selected && ent.Comp.Connected == (selected != null))
            return;

        // A running domain belongs to one physical server, including its upgrades and tampering state.
        if (_bitrunning.ActiveConsole == ent.Owner)
        {
            if (ent.Comp.Server is { } current && current != shuttingDown && !TerminatingOrDeleted(current) &&
                HasComp<PirateQuantumServerComponent>(current) &&
                _links.Adjacent(current, ent.Owner) && this.IsPowered(current, EntityManager) &&
                !EntityManager.IsQueuedForDeletion(current))
                return;
            StopDomain(ent);
        }

        ent.Comp.Server = selected;
        ent.Comp.Connected = selected != null;
        Dirty(ent.Owner, ent.Comp);

        if (selected == null)
            _ui.CloseUi(ent.Owner, Key);
        else if (_ui.IsUiOpen(ent.Owner, Key))
            UpdateConsole(ent);
    }

    private void OnOpened(Entity<PirateQuantumConsoleComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (!CanUse(ent, args.Actor))
            return;

        _ui.SetUiState(ent.Owner, Key, BuildState(GetSource(ent), ent.Comp.Monitor));
    }

    private void OnClosed(Entity<PirateQuantumConsoleComponent> ent, ref BoundUIClosedEvent args)
    {
        ent.Comp.NextRefresh.Remove(args.Actor);
        StopWatching(args.Actor, ent.Owner);
        _bitrunning.OnOperatorClosed(ent.Owner, args.Actor);
        if (!TerminatingOrDeleted(ent.Owner) && !_ui.IsUiOpen(ent.Owner, Key))
            _ui.SetUiState(ent.Owner, Key, null);
    }

    private bool CanUse(Entity<PirateQuantumConsoleComponent> ent, EntityUid user)
    {
        if (!ent.Comp.Connected || !this.IsPowered(ent.Owner, EntityManager) || !_ui.IsUiOpen(ent.Owner, Key, user))
        {
            _ui.CloseUi(ent.Owner, Key, user);
            return false;
        }

        if (ent.Comp.Monitor || _access.IsAllowed(user, ent.Owner))
            return true;

        _popup.PopupEntity(Loc.GetString("pirate-quantum-console-access-denied"), ent.Owner, user, PopupType.SmallCaution);
        _ui.CloseUi(ent.Owner, Key, user);
        return false;
    }

    private void OnSetDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleSetDomainMessage args)
        => StartDomain(ent, args.Actor, args.Id, false);

    private void OnRandomizeDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleRandomizeMessage args)
        => StartDomain(ent, args.Actor, null, true);

    private void StartDomain(Entity<PirateQuantumConsoleComponent> ent, EntityUid user, string? id, bool randomize)
    {
        var comp = ent.Comp;
        if (comp.Monitor || _bitrunning.ActiveConsole != null)
            return;

        UpdateConnection(ent);
        if (!CanUse(ent, user) || !TryComp<PirateQuantumServerComponent>(comp.Server, out var server))
            return;

        PirateQuantumConsoleDomainState? domain;
        if (randomize)
        {
            if (server.Stars < 1)
                return;

            var pool = PirateQuantumConsoleDomainState.Domains.Where(d => d.Cost is > 0 and < 20 && d.CanLoad(server.Stars)).ToList();
            if (pool.Count == 0)
                return;

            domain = _random.Pick(pool);
        }
        else
        {
            domain = PirateQuantumConsoleDomainState.Domains.FirstOrDefault(d => d.Id == id);
            if (domain == null || !domain.CanLoad(server.Stars))
                return;
        }

        var remaining = _bitrunning.NextLoad - _timing.CurTime;
        if (remaining > TimeSpan.Zero)
        {
            _popup.PopupEntity(Loc.GetString("pirate-quantum-console-cooldown", ("seconds", (int) Math.Ceiling(remaining.TotalSeconds))),
                ent.Owner, user, PopupType.SmallCaution);
            return;
        }

        if (!_bitrunning.EnsureMap(ent.Owner, domain))
        {
            _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-failed"), ent.Owner, user, PopupType.MediumCaution);
            return;
        }

        comp.ActiveDomain = domain.Id;
        comp.Randomized = randomize;
        comp.Completed = false;
        server.Stars -= domain.Cost;
        var name = randomize ? "???" : Loc.GetString(domain.Name);
        _popup.PopupEntity(Loc.GetString("pirate-quantum-console-domain-loaded", ("name", name)), ent.Owner, PopupType.Medium);
        UpdateAllConsoles();
    }

    private void OnToggleBroadcast(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleBroadcastMessage args)
    {
        if (ent.Comp.Monitor || ent.Comp.Broadcast == args.Enabled || _timing.CurTime < ent.Comp.NextBroadcast ||
            !CanUse(ent, args.Actor))
            return;

        ent.Comp.Broadcast = args.Enabled;
        if (_bitrunning.ActiveConsole == ent.Owner)
        {
            ent.Comp.NextBroadcast = _timing.CurTime + TimeSpan.FromSeconds(5);
            UpdateAllConsoles();
        }
        else
        {
            ent.Comp.NextBroadcast = _timing.CurTime + TimeSpan.FromSeconds(1);
            UpdateConsole(ent);
        }
    }

    private void OnRefresh(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleRefreshMessage args)
    {
        if (_timing.CurTime < ent.Comp.NextRefresh.GetValueOrDefault(args.Actor) || !CanUse(ent, args.Actor))
            return;

        ent.Comp.NextRefresh[args.Actor] = _timing.CurTime + TimeSpan.FromSeconds(1);
        UpdateConsole(ent, healthOnly: true, recipient: args.Actor);
    }

    private void OnStopDomain(Entity<PirateQuantumConsoleComponent> ent, ref PirateQuantumConsoleStopDomainMessage args)
    {
        if (!ent.Comp.Monitor && _bitrunning.ActiveConsole == ent.Owner && !_bitrunning.ShuttingDown && CanUse(ent, args.Actor))
            _bitrunning.RequestShutdown(ent.Owner, args.Actor);
    }

    private void StopDomain(Entity<PirateQuantumConsoleComponent> ent)
    {
        if (_bitrunning.ActiveConsole == ent.Owner)
            _bitrunning.UnloadDomain();
    }

    private void OnConsoleUpdateRequest(PirateQuantumConsoleUpdateEvent args)
    {
        // A better server may have powered up while the active host was pinned to its original server.
        if (_bitrunning.ActiveConsole == null)
            UpdateAllConnections();
        UpdateAllConsoles();
    }

    private void OnAvatarDamaged(PirateQuantumAvatarHealthChangedEvent args)
        => _healthChanged = true;

    public override void Update(float frameTime)
    {
        UpdateCameras();
        if (!_healthChanged || _timing.CurTime < _nextHealthUpdate)
            return;

        _healthChanged = false;
        _nextHealthUpdate = _timing.CurTime + TimeSpan.FromSeconds(1);
        if (_bitrunning.ActiveConsole != null)
            UpdateAllConsoles(healthOnly: true);
    }

    private void UpdateAllConsoles(bool healthOnly = false)
    {
        if (!healthOnly)
        {
            // This full roster includes changes from the same attach or detach event.
            _healthChanged = false;
            UpdateCameras();
        }

        PirateQuantumConsoleState? broadcast = null;
        PirateQuantumRosterMessage? roster = null;
        var query = EntityQueryEnumerator<PirateQuantumConsoleComponent, ActiveUserInterfaceComponent>();
        while (query.MoveNext(out var uid, out var comp, out _))
        {
            if (TerminatingOrDeleted(uid) || !_ui.IsUiOpen(uid, Key))
                continue;

            if (comp.Monitor && TryGetBroadcast(uid, out var source))
            {
                roster ??= BuildRoster(source.Owner, true);
                if (!healthOnly)
                    _ui.SetUiState(uid, Key, broadcast ??= BuildState(source, true));
                _ui.ServerSendUiMessage(uid, Key, roster);
            }
            else if (!healthOnly || _bitrunning.ActiveConsole == uid)
                UpdateConsole((uid, comp), healthOnly);
        }
    }

    private bool TryGetBroadcast(EntityUid monitor, out Entity<PirateQuantumConsoleComponent> source)
    {
        source = default;
        if (_bitrunning.ActiveConsole is not { } uid || !TryComp<PirateQuantumConsoleComponent>(uid, out var comp)
            || !comp.Broadcast || !comp.Connected || Transform(uid).GridUid != Transform(monitor).GridUid)
            return false;

        source = (uid, comp);
        return true;
    }

    private Entity<PirateQuantumConsoleComponent> GetSource(Entity<PirateQuantumConsoleComponent> ent)
        => ent.Comp.Monitor && TryGetBroadcast(ent.Owner, out var host) ? host : ent;

    private void UpdateConsole(Entity<PirateQuantumConsoleComponent> ent, bool healthOnly = false, EntityUid? recipient = null)
    {
        var source = GetSource(ent);
        if (!healthOnly)
            _ui.SetUiState(ent.Owner, Key, BuildState(source, ent.Comp.Monitor));

        if (source.Owner != _bitrunning.ActiveConsole)
            return;

        var roster = BuildRoster(source.Owner, ent.Comp.Monitor);
        if (recipient is { } actor)
        {
            _ui.ServerSendUiMessage(ent.Owner, Key, roster, actor);
            return;
        }

        foreach (var viewer in _ui.GetActors(ent.Owner, Key))
        {
            if (ent.Comp.Monitor || _access.IsAllowed(viewer, ent.Owner))
                _ui.ServerSendUiMessage(ent.Owner, Key, roster, viewer);
        }
    }

    private PirateQuantumConsoleState BuildState(Entity<PirateQuantumConsoleComponent> source, bool monitor)
    {
        var active = _bitrunning.ActiveConsole == source.Owner;
        var comp = source.Comp;
        var state = new PirateQuantumConsoleState
        {
            Monitor = monitor,
            Broadcast = comp.Broadcast,
            Busy = !monitor && !active && _bitrunning.ActiveConsole != null,
        };

        if (!monitor)
        {
            if (TryComp<PirateQuantumServerComponent>(comp.Server, out var parts))
            {
                state.Stars = parts.Stars;
                state.Scanner = parts.Scanner;
            }
            state.Grades = new(_bitrunning.Grades);
        }

        if (!active)
            return state;

        state.ActiveDomain = comp.Randomized ? "???" : comp.ActiveDomain;
        state.Randomized = comp.Randomized;
        state.Completed = comp.Completed;
        state.ShuttingDown = _bitrunning.ShuttingDown;
        state.RemainingAvatars = _bitrunning.RemainingAvatars;

        return state;
    }

    private PirateQuantumRosterMessage BuildRoster(EntityUid console, bool monitor)
    {
        var roster = new PirateQuantumRosterMessage();
        var clients = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (clients.MoveNext(out var owner, out var session))
        {
            var avatar = session.Avatar;
            if (session.Ending || session.Console != console || TerminatingOrDeleted(avatar))
                continue;

            AddClient(avatar, monitor ? string.Empty : MetaData(owner).EntityName);
        }

        if (monitor)
        {
            var actors = EntityQueryEnumerator<PirateBitrunningThreatActorComponent>();
            while (actors.MoveNext(out var helper, out var role))
            {
                if (role.Role == PirateBitrunningThreatRole.Helper && _bitrunning.IsActiveHelper(helper))
                    AddClient(helper, string.Empty);
            }
        }

        return roster;

        void AddClient(EntityUid avatar, string pilot)
        {
            TryComp<DamageableComponent>(avatar, out var damage);
            roster.Clients.Add(new PirateQuantumConsoleClientState(
                pilot,
                MetaData(avatar).EntityName,
                _bitrunning.HealthPercent(avatar, damage) ?? 100f,
                GetGroupDamage(damage, "Brute"),
                GetGroupDamage(damage, "Burn"),
                GetGroupDamage(damage, "Toxin"),
                GetGroupDamage(damage, "Airloss"),
                monitor && _bitrunning.CanBroadcastAvatar(avatar) ? GetNetEntity(avatar) : null));
        }
    }

    private static float GetGroupDamage(DamageableComponent? damage, string group)
        => damage != null && damage.DamagePerGroup.TryGetValue(group, out var value) ? value.Float() : 0f;
}
