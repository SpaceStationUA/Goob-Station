// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Content.Server.Atmos.EntitySystems;
using Content.Server.Mind;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Actions;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Station;
using Content.Shared.Throwing;
using Robust.Server.GameObjects;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.ArenaConsole;

public sealed partial class ADTArenaSystem : EntitySystem
{
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;
    [Dependency] private ISharedPlayerManager _players = default!;
    [Dependency] private MindSystem _mind = default!;
    [Dependency] private MindExamineSystem _mindExamine = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedActionsSystem _actions = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedContainerSystem _container = default!;
    [Dependency] private AtmosphereSystem _atmosphere = default!;
    [Dependency] private ExamineSystemShared _examine = default!;
    [Dependency] private SharedHandsSystem _hands = default!;
    [Dependency] private SharedPointLightSystem _light = default!;
    [Dependency] private MapLoaderSystem _mapLoader = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private MetaDataSystem _metaData = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedStationSpawningSystem _spawning = default!;
    [Dependency] private ThrowingSystem _throwing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;
    [Dependency] private ViewSubscriberSystem _viewSubscriber = default!;

    private static readonly TimeSpan ViewerCheckInterval = TimeSpan.FromSeconds(1);

    private TimeSpan _nextViewerCheck;

    private readonly List<Entity<ADTArenaSessionComponent>> _regen = new();
    private readonly List<Entity<ADTArenaSessionComponent>> _starting = new();
    private readonly List<EntityUid> _ending = new();
    private readonly List<Entity<ADTArenaConsoleComponent>> _installed = new();

    public override void Initialize()
    {
        base.Initialize();

        InitializeHardware();
        InitializeSession();
        InitializeRules();
        InitializeRealWorld();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        var installs = EntityQueryEnumerator<ADTArenaConsoleComponent>();
        while (installs.MoveNext(out var uid, out var console))
        {
            if (console.Installing != null && now >= console.InstallEnd)
                _installed.Add((uid, console));
        }

        foreach (var install in _installed)
        {
            FinishInstall(install);
        }

        _installed.Clear();

        var query = EntityQueryEnumerator<ADTArenaSessionComponent>();
        while (query.MoveNext(out var uid, out var session))
        {
            // Pirate: prune disconnected pads before loading a map, including on round changes.
            if (now >= _nextViewerCheck || now >= session.StartAt || now >= session.RegenAt)
                CheckPads(uid, session);

            if (session.Players.Count == 0 || session.EndAt is { } endAt && now >= endAt)
            {
                _ending.Add(uid);
                continue;
            }

            if (session.StartAt is { } startAt)
            {
                if (now >= startAt)
                    _starting.Add((uid, session));

                continue;
            }

            if (session.RegenAt is { } regenAt && now >= regenAt)
                _regen.Add((uid, session));
        }

        foreach (var console in _ending)
        {
            EndSession(console);
        }

        foreach (var session in _starting)
        {
            if (!TerminatingOrDeleted(session))
                BeginSession(session);
        }

        foreach (var session in _regen)
        {
            if (!TerminatingOrDeleted(session))
                StartRound(session);
        }

        _ending.Clear();
        _starting.Clear();
        _regen.Clear();

        if (now < _nextViewerCheck)
            return;

        _nextViewerCheck = now + ViewerCheckInterval;
        UpdateViewers();
    }
}
