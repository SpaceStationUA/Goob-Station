// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.EntitySystems;
using Content.Server.Power.EntitySystems;
using Content.Shared._Goobstation.Wizard.FadingTimedDespawn;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Atmos;
using Content.Shared.DoAfter;
using Content.Shared.GameTicking;
using Content.Shared.Gravity;
using Content.Shared.Mind;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Popups;
using Content.Shared.Shuttles.Components;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningSystem
{
    [Dependency] private readonly PirateBitrunnerPointsSystem _points = default!;
    [Dependency] private readonly AtmosphereSystem _atmos = default!;

    [Dependency] private readonly PirateBitrunningThreatSystem _threats = default!;
    [Dependency] private readonly PirateBitrunningLinkSystem _links = default!;

    private static readonly TimeSpan UpdateInterval = TimeSpan.FromMilliseconds(100);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromMinutes(3);
    private readonly List<EntityUid> _spawns = new();
    private readonly List<EntityUid> _exits = new();
    private readonly List<EntityUid> _goals = new();
    private readonly List<EntityUid> _crates = new();
    private PirateQuantumConsoleDomainState? _domain;
    private EntityUid? _map;
    private EntityUid? _grid;
    // Nova reuses viable avatars. Key them by mind so a different player using the pod cannot inherit one.
    private readonly Dictionary<EntityUid, EntityUid> _standby = new();
    private int _nextSpawn;
    private TimeSpan _nextUpdate;
    private TimeSpan _idleDeadline;
    private string? _forgeWarning;
    private TimeSpan? _evacuateAt;
    private bool _completed;

    public EntityUid? ActiveConsole { get; private set; }
    public EntityUid? ActiveServer { get; private set; }
    public TimeSpan NextLoad { get; private set; }
    public int RemainingAvatars => _spawns.Count - _nextSpawn;

    public bool EnsureMap(EntityUid console, PirateQuantumConsoleDomainState domain)
    {
        if (ActiveConsole != null || _timing.CurTime < NextLoad ||
            !TryComp<PirateQuantumConsoleComponent>(console, out var config))
            return false;

        NextLoad = _timing.CurTime + TimeSpan.FromSeconds(15);
        if (!_mapLoader.TryLoadGrid(new ResPath($"/Maps/_Pirate/VirtualDomains/{domain.Id}.yml"),
                out var map, out var grid, new DeserializationOptions { InitializeMaps = true }))
            return false;

        _map = map.Value.Owner;
        _grid = grid.Value.Owner;
        // Cache just this instance's markers, even while a previous map is queued for deletion.
        FindOnGrid<PirateBitrunningSpawnMarkerComponent>(_spawns);
        FindOnGrid<PirateBitrunningExitMarkerComponent>(_exits);
        FindOnGrid<PirateBitrunningDeliveryPointComponent>(_goals);
        FindOnGrid<PirateBitrunningCrateComponent>(_crates);
        FindOnGrid<PirateBitrunningCuriosityComponent>(_curiosities);
        SetCuriosityRewards(domain.Id);
        if (_spawns.Count == 0 || _exits.Count == 0 || _goals.Count == 0 || _crates.Count != 1)
        {
            ClearMap();
            return false;
        }

        // The open asteroid is a separate simulation. It must not vent into space or fly to the station.
        EnsureComp<PreventFTLComponent>(grid.Value.Owner);
        var gravity = EnsureComp<GravityComponent>(grid.Value.Owner);
        gravity.Enabled = gravity.Inherent = true;
        Dirty(grid.Value.Owner, gravity);
        // Entities on the grid initialized while gravity was off, so refresh their weightless state.
        var gravityChanged = new GravityChangedEvent(grid.Value.Owner, true);
        RaiseLocalEvent(grid.Value.Owner, ref gravityChanged, true);
        var moles = new float[Atmospherics.AdjustedNumberOfGases];
        moles[(int) Gas.Oxygen] = Atmospherics.OxygenMolesStandard;
        moles[(int) Gas.Nitrogen] = Atmospherics.NitrogenMolesStandard;
        _atmos.SetMapAtmosphere(map.Value.Owner, false, new GasMixture(moles, Atmospherics.T20C));
        var light = EnsureComp<MapLightComponent>(map.Value.Owner);
        light.AmbientLightColor = Color.FromSrgb(Color.FromHex("#92A6B8"));
        Dirty(map.Value.Owner, light);

        if (domain.Id == "psyker_shuffle" && !ShuffleCache(_crates[0]) ||
            !_objectives.InitializeDomain(domain.Id, grid.Value.Owner, _crates[0]))
        {
            ClearMap();
            return false;
        }

        ActiveConsole = console;
        _domain = domain;
        _runStart = _timing.CurTime;
        TryComp<PirateQuantumServerComponent>(config.Server, out var server);
        ActiveServer = server != null ? config.Server : null;
        _servoBonus = (server?.Servos ?? 2) * 0.1f;
        _cooldown = Cooldown(server?.Capacitor ?? 1);
        _threats.BeginDomain(console, grid.Value.Owner, domain.Id, server?.Scanner ?? 1, config.Server);
        _idleDeadline = _timing.CurTime + IdleTimeout;
        return true;
    }

    private void FindOnGrid<T>(List<EntityUid> entities) where T : Component
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.GridUid == _grid)
                entities.Add(uid);
        }
    }

    private void OnSupport(Entity<PirateQuantumConsoleComponent> ent, ref PirateBitrunningSupportEvent args)
    {
        if (ent.Owner != ActiveConsole || _completed || ShuttingDown)
            return;

        if (args.Anchor is { } marker)
        {
            if (!IsAvailable(marker) || Transform(marker).GridUid != _grid || _spawns.Contains(marker))
                return;

            if (!args.CheckOnly)
                _spawns.Add(marker);
        }
        else if (!args.DomainOnly && RemainingAvatars <= 0)
            return;
        else if (!args.DomainOnly && !args.CheckOnly)
            _nextSpawn++;

        args.Allowed = true;
    }

    private bool CanEnter(EntityUid pod)
    {
        return !_completed && !ShuttingDown && ActiveConsole is { } console && IsLinkedPod(console, pod);
    }

    private bool IsLinkedPod(EntityUid console, EntityUid pod)
    {
        return TryComp<PirateQuantumConsoleComponent>(console, out var comp) && comp.Connected &&
               this.IsPowered(console, EntityManager) && comp.Server is { } server && IsAvailable(server) &&
               _links.InRange(server, pod);
    }

    private bool TryGetSpawn(out EntityCoordinates coordinates)
    {
        while (_nextSpawn < _spawns.Count)
        {
            var marker = _spawns[_nextSpawn++];
            if (!IsAvailable(marker) || Transform(marker).GridUid != _grid)
                continue;

            coordinates = Transform(marker).Coordinates;
            return true;
        }

        coordinates = default;
        return false;
    }

    private bool IsAvailable(EntityUid uid)
        => !TerminatingOrDeleted(uid) && !EntityManager.IsQueuedForDeletion(uid);

    private bool IsStandbyAvatar(EntityUid avatar)
        => IsAvailable(avatar) && Transform(avatar).GridUid == _grid && _mobState.IsAlive(avatar);

    private bool HasLivingStandbyAvatar()
    {
        foreach (var (mind, avatar) in _standby)
        {
            if (IsStandbyAvatar(avatar))
                return true;

            _standby.Remove(mind);
        }

        return false;
    }

    private bool InDomainRange(EntityUid entity, EntityUid marker, float radius)
        => _grid != null && IsAvailable(entity) && IsAvailable(marker) &&
           Transform(marker).GridUid == _grid && Transform(entity).GridUid == _grid &&
           _transform.InRange(entity, marker, radius);

    // Pirate: leaving the domain only starts on the exit marker tile, not next to it or on a delivery tile.
    private bool IsOnMarkerTile(EntityUid entity, EntityUid marker)
    {
        if (!TryComp<TransformComponent>(entity, out var entityXform) ||
            !TryComp<TransformComponent>(marker, out var markerXform) ||
            entityXform.GridUid is not { } gridUid || gridUid != markerXform.GridUid ||
            !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        return _mapSystem.TileIndicesFor(gridUid, grid, entityXform.Coordinates) ==
               _mapSystem.TileIndicesFor(gridUid, grid, markerXform.Coordinates);
    }

    public void UnloadDomain()
    {
        if (ActiveConsole is not { } console)
            return;

        ActiveConsole = null;
        NextLoad = _timing.CurTime + _cooldown;
        if (TryComp<PirateQuantumConsoleComponent>(console, out var comp))
        {
            comp.ActiveDomain = null;
            comp.Randomized = false;
            comp.Completed = false;
        }

        var sessions = AllEntityQuery<PirateBitrunningSessionComponent>();
        while (sessions.MoveNext(out var owner, out var session))
        {
            if (!_completed)
                NotifyAvatar(session.Avatar, "pirate-bitrunner-domain-aborted");
            EndSession(owner, session, causeDamage: !_completed);
        }

        var pods = EntityQueryEnumerator<PirateActiveNetpodComponent, PirateNetpodComponent>();
        while (pods.MoveNext(out var uid, out _, out var pod))
        {
            if (pod.EnterDoAfterId != null)
                OpenPod((uid, pod));
        }

        ClearMap();
        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private void ClearMap()
    {
        if (_domain != null)
            _threats.EndDomain();

        _injured.Clear();
        if (_map is { } map && IsAvailable(map))
            QueueDel(map);

        _domain = null;
        _map = null;
        _grid = null;
        ClearShutdown();
        _evacuateAt = null;
        _completed = false;
        _forgeWarning = null;
        _standby.Clear();
        _nextSpawn = 0;
        _spawns.Clear();
        _exits.Clear();
        _goals.Clear();
        _crates.Clear();
        _curiosities.Clear();
        _secondaryLoot.Clear();
    }

    private void OnRoundRestart(RoundRestartCleanupEvent args)
    {
        ActiveConsole = null;
        ActiveServer = null;
        ClearMap();
        _grades.Clear();
        _techDisks.Clear();
        NextLoad = _nextUpdate = TimeSpan.Zero;
    }

    private void UpdateServerVisuals(TimeSpan now)
    {
        var servers = EntityQueryEnumerator<PirateQuantumServerComponent>();
        while (servers.MoveNext(out var uid, out var server))
        {
            var state = PirateQuantumServerVisualState.Idle;
            if (!this.IsPowered(uid, EntityManager))
                state = PirateQuantumServerVisualState.Off;
            else if (ActiveConsole != null && ActiveServer == uid)
                state = PirateQuantumServerVisualState.Active;
            else if (ActiveConsole == null && ActiveServer == uid && now < NextLoad)
                state = PirateQuantumServerVisualState.Cooling;

            if (server.VisualState == state)
                continue;

            server.VisualState = state;
            _appearance.SetData(uid, PirateQuantumServerVisuals.State, state);
        }
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + UpdateInterval;
        var effects = EntityQueryEnumerator<PirateCyberspaceTransitionComponent>();
        while (effects.MoveNext(out var uid, out var effect))
        {
            if (now >= effect.EndTime)
                RemCompDeferred<PirateCyberspaceTransitionComponent>(uid);
        }

        var pods = EntityQueryEnumerator<PirateActiveNetpodComponent, PirateNetpodComponent>();
        while (pods.MoveNext(out var uid, out _, out var pod))
            UpdatePod((uid, pod), now);

        UpdateServerVisuals(now);

        if (ActiveConsole is not { } console)
            return;

        if (!IsAvailable(console) || _grid is not { } grid || !IsAvailable(grid) ||
            _map is not { } map || !IsAvailable(map) || now >= _evacuateAt)
        {
            UnloadDomain();
            return;
        }

        // Removing an operator can remove the DoAfter component without raising its event.
        if (_shutdownDoAfter is { } pending && _doAfter.GetStatus(pending) == DoAfterStatus.Invalid)
            ShutdownInterrupted(console);

        if (!EntityQueryEnumerator<PirateBitrunningSessionComponent>().MoveNext(out _, out _))
        {
            // Once a shutdown has begun it remains interruptible, even if every runner leaves.
            if (_completed || now >= _idleDeadline)
                UnloadDomain();
            else if (!HasLivingStandbyAvatar())
                _threats.SleepIfEmpty();
            return;
        }

        _idleDeadline = now + IdleTimeout;
        if (_curiosities.Count != 0)
            DeliverCuriosities(console);
        if (_completed)
            return;

        foreach (var crate in _crates)
        {
            foreach (var point in _goals)
            {
                if (!InDomainRange(crate, point, 1.5f))
                    continue;

                HandleDelivery(console, crate);
                return;
            }
        }
    }

    private void UpdatePod(Entity<PirateNetpodComponent> ent, TimeSpan now)
    {
        var pod = ent.Comp;
        if (now >= pod.ClosingEnd)
        {
            pod.ClosingEnd = null;
            RefreshNetpodVisual(ent, force: true);
        }

        if (now >= pod.OpeningEnd)
        {
            pod.OpeningEnd = null;
            RefreshNetpodVisual(ent, force: true);
            RemCompDeferred<PirateActiveNetpodComponent>(ent);
            return;
        }

        if (now >= pod.AutoDisconnectEnd)
        {
            AutoDisconnect(ent);
            return;
        }

        if (pod.Occupant is not { } owner)
            return;

        if (!IsAvailable(owner))
        {
            ForceDisconnect(ent, owner);
            return;
        }

        // Healing continues while the pod drains after disconnect.
        if ((pod.Connected || pod.AutoDisconnectEnd != null) && now >= pod.NextHeal && _mobState.IsAlive(owner))
        {
            pod.NextHeal = now + TimeSpan.FromSeconds(1);
            HealOccupant(owner, pod.HealingPerSecond, pod.HealingBloodPerSecond);
        }

        if (!pod.Connected)
            return;

        if (!TryComp<PirateBitrunningSessionComponent>(owner, out var session) ||
            !IsAvailable(session.Avatar) || !_mobState.IsAlive(owner) || _mobState.IsDead(session.Avatar) ||
            !TryComp<MindComponent>(session.Mind, out var mind) || mind.VisitingEntity != session.Avatar ||
            Transform(session.Avatar).MapUid != _map || !IsAvailable(session.Console) || !IsLinkedPod(session.Console, ent.Owner))
        {
            ForceDisconnect(ent, owner);
            return;
        }

        if (!_playerManager.TryGetSessionByEntity(session.Avatar, out _))
        {
            session.OfflineSince ??= now;
            if (now - session.OfflineSince >= TimeSpan.FromSeconds(30))
                EndSession(owner, session, causeDamage: false, standby: true);
            return;
        }

        session.OfflineSince = null;
        if (session.ExitDoAfterId != null || now < session.NextExitAttempt)
            return;

        var avatar = session.Avatar;
        foreach (var exit in _exits)
        {
            if (!InDomainRange(avatar, exit, pod.ExitRadius) || !IsOnMarkerTile(avatar, exit))
                continue;

            session.NextExitAttempt = now + TimeSpan.FromSeconds(0.5);
            var doAfter = new DoAfterArgs(EntityManager, avatar, pod.ExitDelay,
                new PirateBitrunnerExitDoAfterEvent(), exit, target: exit)
            {
                BreakOnMove = true,
                NeedHand = false,
                RequireCanInteract = false,
                DistanceThreshold = pod.ExitRadius,
                MovementThreshold = 0.5f,
                BlockDuplicate = true,
            };

            if (!_doAfter.TryStartDoAfter(doAfter, out session.ExitDoAfterId))
                session.ExitDoAfterId = null;
            else if (session.ExitDoAfterId != null)
                _popup.PopupEntity(Loc.GetString("pirate-bitrunner-netpod-disconnecting"), avatar, avatar);
            break;
        }
    }

    private void HandleDelivery(EntityUid console, EntityUid crate)
    {
        if (_domain == null || !TryComp<PirateQuantumConsoleComponent>(console, out var comp) ||
            comp.ActiveDomain != _domain.Id || comp.Completed || !_objectives.CanDeliver(crate) ||
            !TryComp<PirateQuantumServerComponent>(comp.Server, out var server) ||
            !TryComp<PirateBitrunningCrateComponent>(crate, out var cache))
            return;

        // Pushing the cache with another object must not bypass the gondola puzzle.
        if (HasComp<PirateGondolaCrateComponent>(crate) &&
            (!TryComp<PullableComponent>(crate, out var pullable) ||
             pullable.Puller is not { } puller || !HasComp<PirateBitrunningCombatantComponent>(puller)))
            return;

        if (FindOutput(console) is not { } output)
            return;

        ClearShutdown();
        _completed = comp.Completed = true;
        _evacuateAt = _timing.CurTime + TimeSpan.FromSeconds(30);
        server.Stars += _domain.Reward + (comp.Randomized ? 1 : 0);

        // Fade the cache out instead of deleting it on the delivery tick.
        var fading = EnsureComp<FadingTimedDespawnComponent>(crate);
        fading.Lifetime = 0f;
        fading.FadeOutTime = 1.5f;
        Dirty(crate, fading);
        SpawnAttachedTo("PirateBitrunningDeliveryEffect", Transform(crate).Coordinates);
        _audio.PlayPvs(BlinkSound, crate, BlinkParams);

        var reward = SpawnAttachedTo(cache.DecryptedCrate, Transform(output).Coordinates);
        if (TryComp<PirateBitrunningRewardComponent>(reward, out var payout))
            RateRun(console, comp.Randomized, _domain, payout, Transform(output).Coordinates);
        FlickerByteforge(output);

        // Nova pays each connected runner for the base reward. The random bonus belongs to the console.
        var sessions = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (sessions.MoveNext(out var owner, out var session))
        {
            if (session.Console != console || session.Ending || !IsAvailable(session.Avatar))
                continue;

            var awarded = _points.Award(owner, _domain.Reward);
            NotifyAvatar(session.Avatar, awarded ? "pirate-bitrunner-domain-paid" : "pirate-bitrunner-domain-completed",
                awarded ? _domain.Reward * PirateBitrunnerPointsSystem.PointsPerStar : 0);
        }

        RaiseLocalEvent(new PirateQuantumConsoleUpdateEvent());
    }

    private EntityUid? FindOutput(EntityUid console)
    {
        EntityUid? output = null;
        var hasServer = false;
        var hasNearby = false;
        if (TryComp<PirateQuantumConsoleComponent>(console, out var config) &&
            config.Server is { } server && IsAvailable(server))
        {
            hasServer = true;
            output = _links.FindForge(server, out hasNearby);
        }

        if (output == null)
        {
            var warning = !hasServer ? "pirate-quantum-console-no-server"
                : hasNearby ? "pirate-bitrunner-no-forge"
                : "pirate-bitrunner-no-forge-range";
            if (_forgeWarning != warning)
                NotifyAll(warning);
            _forgeWarning = warning;
            return null;
        }

        _forgeWarning = null;
        return output;
    }

    private void NotifyAll(string message)
    {
        var query = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (query.MoveNext(out _, out var session))
            NotifyAvatar(session.Avatar, message);
    }

    private void NotifyAvatar(EntityUid avatar, string message, int points = 0)
    {
        if (!IsAvailable(avatar))
            return;

        PlayLocalSound(avatar, AlertSound, AlertParams);
        var text = points > 0 ? Loc.GetString(message, ("points", points)) : Loc.GetString(message);
        _popup.PopupEntity(text, avatar, avatar, PopupType.MediumCaution);
    }
}
