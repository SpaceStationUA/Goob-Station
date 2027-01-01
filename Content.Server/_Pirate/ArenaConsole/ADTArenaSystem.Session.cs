// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using System.Linq;
using Content.Goobstation.Common.Body;
using Content.Server.Ghost;
using Content.Shared._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Events;
using Content.Shared.Damage.Systems;
using Content.Server.Atmos.Components;
using Content.Server.Body.Systems;
using Content.Shared.Light.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.SSDIndicator;
using Robust.Shared.EntitySerialization;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.ArenaConsole;

public sealed partial class ADTArenaSystem
{
    private void InitializeSession()
    {
        SubscribeLocalEvent<ADTArenaConsoleComponent, ADTArenaLaunchMessage>(OnLaunchMessage);
        SubscribeLocalEvent<ADTArenaConsoleComponent, ADTArenaStopMessage>(OnStopMessage);
        SubscribeLocalEvent<ADTArenaConsoleComponent, ADTArenaLeaveMessage>(OnLeaveMessage);

        SubscribeLocalEvent<ADTArenaPlayerComponent, DamageChangedEvent>(OnPlayerDamaged);
        SubscribeLocalEvent<ADTArenaPlayerComponent, MobStateChangedEvent>(OnPlayerMobState);
        SubscribeLocalEvent<ADTArenaPlayerComponent, MindRemovedMessage>(OnPlayerMindRemoved);
        SubscribeLocalEvent<ADTArenaPlayerComponent, PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<ADTArenaPlayerComponent, ComponentShutdown>(OnPlayerShutdown);

        SubscribeLocalEvent<ADTArenaAvatarComponent, ADTArenaExitActionEvent>(OnExitAction);
        SubscribeLocalEvent<ADTArenaAvatarComponent, PlayerDetachedEvent>(OnAvatarDetached);
        SubscribeLocalEvent<ADTArenaAvatarComponent, BeforeBrainRemovedEvent>(OnAvatarBrainRemoved);
        SubscribeLocalEvent<ADTArenaAvatarComponent, BeingGibbedEvent>(OnAvatarGibbed, before: [typeof(BodySystem)]);
        SubscribeLocalEvent<ADTArenaAvatarComponent, ComponentShutdown>(OnAvatarShutdown);

        SubscribeLocalEvent<GhostAttemptHandleEvent>(OnGhostAttempt);
    }

    private void OnLaunchMessage(Entity<ADTArenaConsoleComponent> ent, ref ADTArenaLaunchMessage args)
    {
        StartOrJoin(ent, args.Actor, args.Game, args.Mode);
    }

    private void OnStopMessage(Entity<ADTArenaConsoleComponent> ent, ref ADTArenaStopMessage args)
    {
        if (!TryComp<ADTArenaSessionComponent>(ent, out var session))
            return;

        if (FindHeldPad(ent, args.Actor) == null && !session.Players.ContainsValue(args.Actor))
            return;

        EndSession(ent);
    }

    private void OnLeaveMessage(Entity<ADTArenaConsoleComponent> ent, ref ADTArenaLeaveMessage args)
    {
        if (TryComp<ADTArenaPlayerComponent>(args.Actor, out var player) && player.Console == ent.Owner)
            Detach(args.Actor);
    }

    private Entity<ADTArenaGamepadComponent>? FindHeldPad(EntityUid console, EntityUid user)
    {
        foreach (var held in _hands.EnumerateHeld(user))
        {
            if (TryComp<ADTArenaGamepadComponent>(held, out var pad) && pad.Console == console)
                return (held, pad);
        }

        return null;
    }

    private void StartOrJoin(Entity<ADTArenaConsoleComponent> console, EntityUid user, ProtoId<ADTArenaGamePrototype> gameId, int mode)
    {
        if (FindHeldPad(console, user) is not { } pad)
        {
            _popup.PopupEntity(Loc.GetString("adt-arena-need-pad"), user, user);
            return;
        }

        if (!CheckPicture(console, user) || HasComp<ADTArenaPlayerComponent>(user))
            return;

        if (!console.Comp.Installed.Contains(gameId) || !_prototypes.TryIndex(gameId, out var game))
            return;

        if (game.Map != null && !_mind.TryGetMind(user, out _, out _))
            return;

        if (!TryComp<ADTArenaSessionComponent>(console, out var session))
        {
            session = AddComp<ADTArenaSessionComponent>(console);
            session.Game = gameId;
            session.Mode = game.Modes.Count > 0 ? Math.Clamp(mode, 0, game.Modes.Count - 1) : 0;
            session.StartAt = _timing.CurTime + console.Comp.Countdown;

            if (game.Teamplay && game.Map != null)
            {
                foreach (var side in ADTArenaTeams.Sides)
                {
                    session.Scores[side] = 0;
                }
            }

            EntityManager.AddComponents(console, game.GetRules(session.Mode));
        }
        else if (session.Game != gameId)
        {
            _popup.PopupEntity(Loc.GetString("adt-arena-other-game"), user, user);
            return;
        }

        Join(console, (console.Owner, session), game, user, pad, true);
        JoinHolders(console, (console.Owner, session), game);

        if (!TryComp<ADTArenaSessionComponent>(console, out session))
            return;

        if (session.Players.Count == 0)
        {
            EndSession(console);
            return;
        }

        RefreshSession(console, session);
    }

    private void JoinHolders(Entity<ADTArenaConsoleComponent> console, Entity<ADTArenaSessionComponent> session, ADTArenaGamePrototype game)
    {
        foreach (var padUid in console.Comp.Pads.Values.ToArray())
        {
            if (!TryComp<ADTArenaGamepadComponent>(padUid, out var pad)
                || !_container.TryGetContainingContainer(padUid, out var container)
                || !_hands.IsHolding(container.Owner, padUid)
                || HasComp<ADTArenaPlayerComponent>(container.Owner)
                || !_transform.InRange(console.Owner, container.Owner, console.Comp.PadRange))
                continue;

            Join(console, session, game, container.Owner, (padUid, pad), false);
        }
    }

    private void JoinRunning(Entity<ADTArenaGamepadComponent> pad, EntityUid user)
    {
        if (pad.Comp.Console is not { } consoleUid
            || !TryComp<ADTArenaConsoleComponent>(consoleUid, out var console)
            || !TryComp<ADTArenaSessionComponent>(consoleUid, out var session)
            || HasComp<ADTArenaPlayerComponent>(user)
            || !_prototypes.TryIndex(session.Game, out var game))
            return;

        if (!_transform.InRange(consoleUid, user, console.PadRange) || !HasPicture((consoleUid, console)))
            return;

        Join((consoleUid, console), (consoleUid, session), game, user, pad, true);
        RefreshSession((consoleUid, console), session);
    }

    private void Join(
        Entity<ADTArenaConsoleComponent> console,
        Entity<ADTArenaSessionComponent> session,
        ADTArenaGamePrototype game,
        EntityUid user,
        Entity<ADTArenaGamepadComponent> pad,
        bool loud)
    {
        var team = pad.Comp.Team;

        if (session.Comp.EndAt != null || !HasComp<ActorComponent>(user) ||
            game.Map != null && !_mind.TryGetMind(user, out _, out _))
            return;

        if (session.Comp.Players.ContainsKey(team))
        {
            if (loud)
                _popup.PopupEntity(Loc.GetString("adt-arena-team-taken"), user, user);

            return;
        }

        if (game.Teamplay && CountSide(session.Comp, ADTArenaTeams.Side(team)) >= game.GetPerSide(session.Comp.Mode))
        {
            if (loud)
                _popup.PopupEntity(Loc.GetString("adt-arena-side-full"), user, user);

            return;
        }

        session.Comp.Players[team] = user;

        var player = EnsureComp<ADTArenaPlayerComponent>(user);
        player.Console = console;
        player.Pad = pad;
        player.Team = team;

        if (session.Comp.StartAt != null)
        {
            _ui.OpenUi(console.Owner, ADTArenaConsoleUiKey.Key, user);
            return;
        }

        Enter(console, session, game, team, user, player);
    }

    private void CheckPads(EntityUid uid, ADTArenaSessionComponent session)
    {
        if (!TryComp<ADTArenaConsoleComponent>(uid, out var console))
            return;

        // Detach removes the player from the dictionary. During a visit the actor is on the avatar.
        foreach (var team in ADTArenaTeams.All)
        {
            if (!session.Players.TryGetValue(team, out var user))
                continue;

            if (!TryComp<ADTArenaPlayerComponent>(user, out var player) || player.Console != uid || player.Team != team)
            {
                session.Players.Remove(team);
                continue;
            }

            if (!HasValidPad((uid, console), user, player) || session.StartAt != null && !HasComp<ActorComponent>(user))
                Detach(user);
        }
    }

    private bool HasValidPad(Entity<ADTArenaConsoleComponent> console, EntityUid user, ADTArenaPlayerComponent player)
    {
        return player.Pad is { } pad &&
               console.Comp.Pads.TryGetValue(player.Team, out var paired) && paired == pad &&
               TryComp<ADTArenaGamepadComponent>(pad, out var controller) &&
               controller.Console == console.Owner && controller.Team == player.Team &&
               _hands.IsHolding(user, pad) && _transform.InRange(console.Owner, user, console.Comp.PadRange);
    }

    private void Enter(
        Entity<ADTArenaConsoleComponent> console,
        Entity<ADTArenaSessionComponent> session,
        ADTArenaGamePrototype game,
        ADTArenaTeam team,
        EntityUid user,
        ADTArenaPlayerComponent player)
    {
        if (!HasComp<ActorComponent>(user) || !HasValidPad(console, user, player))
        {
            Detach(user);
            return;
        }

        if (game.Map == null)
        {
            _ui.OpenUi(console.Owner, ADTArenaConsoleUiKey.Key, user);
        }
        else
        {
            if (SpawnAvatar(session, game, team) is not { } avatar)
            {
                _popup.PopupEntity(Loc.GetString("adt-arena-load-failed"), user, user);
                Detach(user);
                return;
            }

            if (!game.Teamplay)
                session.Comp.Scores.TryAdd(team, 0);

            if (!ControlAvatar(user, player, avatar))
            {
                Detach(user);
                return;
            }
            _ui.CloseUi(console.Owner, ADTArenaConsoleUiKey.Key, user);
            _audio.PlayPvs(game.RoundStartSound, avatar);
        }

        var joined = new ADTArenaPlayerJoinedEvent(team, user);
        RaiseLocalEvent(console, ref joined);
    }

    private void BeginSession(Entity<ADTArenaSessionComponent> session)
    {
        session.Comp.StartAt = null;

        if (!TryComp<ADTArenaConsoleComponent>(session, out var console) || !_prototypes.TryIndex(session.Comp.Game, out var game))
        {
            EndSession(session);
            return;
        }

        if (game.Map is { } map && !LoadArena(session, map, game))
        {
            foreach (var user in session.Comp.Players.Values)
            {
                _popup.PopupEntity(Loc.GetString("adt-arena-load-failed"), user, user);
            }

            EndSession(session);
            return;
        }

        var started = new ADTArenaRoundStartedEvent(game);
        RaiseLocalEvent(session, ref started);

        foreach (var (team, user) in session.Comp.Players.ToArray())
        {
            if (TryComp<ADTArenaPlayerComponent>(user, out var player))
                Enter((session.Owner, console), session, game, team, user, player);
        }

        if (TerminatingOrDeleted(session) || !HasComp<ADTArenaSessionComponent>(session))
            return;

        RefreshSession((session.Owner, console), session.Comp);
    }

    private void RefreshSession(Entity<ADTArenaConsoleComponent> console, ADTArenaSessionComponent session)
    {
        UpdateHud((console.Owner, session));

        if (console.Comp.Tv is { } tv)
            UpdateTv(tv);

        SyncConsole(console);
    }

    private static int CountSide(ADTArenaSessionComponent session, ADTArenaTeam side)
    {
        var count = 0;

        foreach (var team in session.Players.Keys)
        {
            if (ADTArenaTeams.Side(team) == side)
                count++;
        }

        return count;
    }

    private bool LoadArena(Entity<ADTArenaSessionComponent> session, ResPath path, ADTArenaGamePrototype game)
    {
        var options = new DeserializationOptions
        {
            InitializeMaps = true,
        };

        if (!_mapLoader.TryLoadMap(path, out var map, out _, options))
        {
            Log.Error($"Failed to load arena {path} for {game.ID}.");
            return false;
        }

        _map.SetPaused(map.Value.Comp.MapId, false);
        _map.SetAmbientLight(map.Value.Comp.MapId, game.AmbientLight);
        _metaData.SetEntityName(map.Value.Owner, Loc.GetString(game.Name));

        var grids = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (grids.MoveNext(out var grid, out var gridComp, out var gridXform))
        {
            if (gridXform.MapUid != map.Value.Owner)
                continue;

            RemComp<ImplicitRoofComponent>(grid);

            var atmosphere = EnsureComp<GridAtmosphereComponent>(grid);
            EnsureComp<GasTileOverlayComponent>(grid);
            _atmosphere.RebuildGridAtmosphere((grid, atmosphere, gridComp));
        }

        session.Comp.Map = map.Value.Owner;
        session.Comp.Camera = null;

        var cameras = EntityQueryEnumerator<ADTArenaCameraComponent, TransformComponent>();
        while (cameras.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.MapUid != map.Value.Owner)
                continue;

            session.Comp.Camera = uid;
            break;
        }

        return true;
    }

    private EntityUid? SpawnAvatar(Entity<ADTArenaSessionComponent> session, ADTArenaGamePrototype game, ADTArenaTeam team)
    {
        if (session.Comp.Map is not { } map || !game.Avatars.TryGetValue(team, out var proto))
            return null;

        EntityCoordinates? coordinates = null;
        var rotation = Angle.Zero;
        var side = ADTArenaTeams.Side(team);

        var spawns = EntityQueryEnumerator<ADTArenaSpawnPointComponent, TransformComponent>();
        while (spawns.MoveNext(out _, out var spawn, out var xform))
        {
            if (xform.MapUid != map || (spawn.Team != team && (coordinates != null || spawn.Team != side)))
                continue;

            coordinates = xform.Coordinates;
            rotation = xform.LocalRotation;

            if (spawn.Team == team)
                break;
        }

        if (coordinates == null)
            return null;

        var avatar = SpawnAttachedTo(proto, coordinates.Value);
        _transform.SetLocalRotation(avatar, rotation);

        if (game.Gear.TryGetValue(team, out var gear))
            _spawning.EquipStartingGear(avatar, gear, raiseEvent: false);

        var comp = EnsureComp<ADTArenaAvatarComponent>(avatar);
        comp.Console = session.Owner;
        comp.Team = team;
        Dirty(avatar, comp);

        _metaData.SetEntityName(avatar, Loc.GetString("adt-arena-avatar", ("team", ADTArenaTeams.Name(team))));

        _actions.AddAction(avatar, comp.ExitAction);

        session.Comp.Avatars[team] = avatar;

        var ev = new ADTArenaAvatarSpawnedEvent(team, avatar);
        RaiseLocalEvent(session, ref ev);

        return avatar;
    }

    private bool ControlAvatar(EntityUid user, ADTArenaPlayerComponent player, EntityUid avatar)
    {
        // Pirate: replace only this player's previous arena visit, never a ghost or remote control session.
        if (!_mind.TryGetMind(user, out var mindId, out var mind) || mind.OwnedEntity != user ||
            (mind.VisitingEntity != null && mind.VisitingEntity != player.Avatar) ||
            !_players.TryGetSessionById(mind.UserId, out var session) || session.AttachedEntity != mind.CurrentEntity)
            return false;

        if (mind.VisitingEntity != null)
            _mind.UnVisit(mindId, mind);

        player.Avatar = avatar;
        Comp<ADTArenaAvatarComponent>(avatar).Player = user;

        _mind.Visit(mindId, avatar, mind);
        if (session.AttachedEntity != avatar)
            return false;

        if (TryComp<SSDIndicatorComponent>(user, out var ssd))
        {
            ssd.IsSSD = false;
            Dirty(user, ssd);
        }

        if (TryComp<MindExaminableComponent>(user, out var examinable))
            _mindExamine.SetShowExamineInfo((user, examinable), MindState.None);

        return true;
    }

    public void Detach(EntityUid user)
    {
        RemComp<ADTArenaPlayerComponent>(user);
    }

    private void OnPlayerShutdown(Entity<ADTArenaPlayerComponent> ent, ref ComponentShutdown args)
    {
        var user = ent.Owner;
        var player = ent.Comp;

        if (player.Avatar is { } avatar && _mind.TryGetMind(user, out var mindId, out var mind) && mind.VisitingEntity == avatar)
            _mind.UnVisit(mindId, mind);

        if (!TerminatingOrDeleted(user) && !HasComp<ActorComponent>(user) && TryComp<SSDIndicatorComponent>(user, out var ssd))
        {
            ssd.IsSSD = true;
            Dirty(user, ssd);
            _mindExamine.RefreshMindStatus(user);
        }

        if (player.Console is not { } console || !TryComp<ADTArenaSessionComponent>(console, out var session))
            return;

        if (session.Players.TryGetValue(player.Team, out var current) && current == user)
            session.Players.Remove(player.Team);

        if (session.Avatars.Remove(player.Team, out var avatarUid) && !TerminatingOrDeleted(avatarUid))
            QueueDel(avatarUid);

        var left = new ADTArenaPlayerLeftEvent(player.Team, user);
        RaiseLocalEvent(console, ref left);

        if (session.Players.Count == 0)
        {
            session.EndAt = _timing.CurTime;
            return;
        }

        UpdateHud((console, session));

        if (TryComp<ADTArenaConsoleComponent>(console, out var consoleComp))
            SyncConsole((console, consoleComp));
    }

    private void OnAvatarShutdown(Entity<ADTArenaAvatarComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.Console is not { } console || !TryComp<ADTArenaSessionComponent>(console, out var session))
            return;

        if (session.Avatars.TryGetValue(ent.Comp.Team, out var current) && current == ent.Owner)
            session.Avatars.Remove(ent.Comp.Team);
    }

    private void OnExitAction(Entity<ADTArenaAvatarComponent> ent, ref ADTArenaExitActionEvent args)
    {
        args.Handled = true;

        if (ent.Comp.Player is { } player)
            Detach(player);
    }

    private void OnAvatarDetached(Entity<ADTArenaAvatarComponent> ent, ref PlayerDetachedEvent args)
    {
        if (args.Player.Status == SessionStatus.Disconnected && ent.Comp.Player is { } player)
            Detach(player);
    }

    private void OnPlayerDetached(Entity<ADTArenaPlayerComponent> ent, ref PlayerDetachedEvent args)
    {
        // Tank matches and the countdown use the real player body, without a visiting mind.
        if (args.Player.Status == SessionStatus.Disconnected)
            Detach(ent.Owner);
    }

    // A severed head can take the visiting mind before BeingGibbedEvent or without a full gib.
    private void OnAvatarBrainRemoved(Entity<ADTArenaAvatarComponent> ent, ref BeforeBrainRemovedEvent args)
        => ReturnFromAvatar(ent);

    private void OnAvatarGibbed(Entity<ADTArenaAvatarComponent> ent, ref BeingGibbedEvent args)
        => ReturnFromAvatar(ent);

    private void ReturnFromAvatar(Entity<ADTArenaAvatarComponent> ent)
    {
        if (ent.Comp.Player is { } player && _mind.TryGetMind(player, out var mindId, out var mind) && mind.VisitingEntity == ent.Owner)
            _mind.UnVisit(mindId, mind);
    }

    private void OnGhostAttempt(GhostAttemptHandleEvent args)
    {
        if (args.Handled
            || !args.CanReturnGlobal
            || !TryComp<ADTArenaAvatarComponent>(args.Mind.VisitingEntity, out var avatar)
            || avatar.Player is not { } player)
            return;

        Detach(player);

        args.Handled = true;
        args.Result = true;
    }

    private void OnPlayerMindRemoved(Entity<ADTArenaPlayerComponent> ent, ref MindRemovedMessage args)
    {
        if (!TerminatingOrDeleted(ent))
            Detach(ent);
    }

    private void OnPlayerDamaged(Entity<ADTArenaPlayerComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased)
            return;

        Detach(ent);
        _popup.PopupEntity(Loc.GetString("adt-arena-exit-damaged"), ent.Owner, ent.Owner);
    }

    private void OnPlayerMobState(Entity<ADTArenaPlayerComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            Detach(ent);
    }

    private void StartRound(Entity<ADTArenaSessionComponent> session)
    {
        session.Comp.RegenAt = null;

        if (!_prototypes.TryIndex(session.Comp.Game, out var game) || game.Map is not { } path)
        {
            EndSession(session);
            return;
        }

        var oldMap = session.Comp.Map;

        foreach (var avatar in session.Comp.Avatars.Values)
        {
            if (TryComp<ADTArenaAvatarComponent>(avatar, out var avatarComp))
                avatarComp.Console = null;
        }

        session.Comp.Avatars.Clear();

        if (!LoadArena(session, path, game))
        {
            EndSession(session);
            return;
        }

        var started = new ADTArenaRoundStartedEvent(game);
        RaiseLocalEvent(session, ref started);

        foreach (var (team, user) in session.Comp.Players.ToArray())
        {
            if (!TryComp<ADTArenaPlayerComponent>(user, out var player))
                continue;

            if (SpawnAvatar(session, game, team) is not { } avatar || !ControlAvatar(user, player, avatar))
            {
                Detach(user);
                continue;
            }
            _audio.PlayPvs(game.RoundStartSound, avatar);
        }

        if (oldMap is { } map && !TerminatingOrDeleted(map))
            QueueDel(map);

        session.Comp.RoundOver = false;
        session.Comp.Banner = string.Empty;

        UpdateHud(session);

        if (TryComp<ADTArenaConsoleComponent>(session, out var console) && console.Tv is { } tv)
            UpdateTv(tv);

        if (session.Comp.Camera is not { } camera)
            return;

        // The engine removes disconnected viewers from the old camera, but not from this set.
        session.Comp.Viewers.RemoveWhere(viewer => viewer.Status == SessionStatus.Disconnected);
        foreach (var viewer in session.Comp.Viewers)
        {
            _viewSubscriber.AddViewSubscriber(camera, viewer);
        }
    }

    public void EndSession(EntityUid console)
    {
        if (!TryComp<ADTArenaSessionComponent>(console, out var session))
            return;

        foreach (var user in session.Players.Values.ToArray())
        {
            if (!TryComp<ADTArenaPlayerComponent>(user, out var player))
                continue;

            if (player.Avatar is { } avatar && _mind.TryGetMind(user, out var mindId, out var mind) && mind.VisitingEntity == avatar)
                _mind.UnVisit(mindId, mind);

            player.Console = null;
            RemComp<ADTArenaPlayerComponent>(user);
        }

        session.Players.Clear();

        var ending = new ADTArenaSessionEndingEvent();
        RaiseLocalEvent(console, ref ending);

        if (session.Camera is { } camera && Exists(camera))
        {
            foreach (var viewer in session.Viewers)
            {
                _viewSubscriber.RemoveViewSubscriber(camera, viewer);
            }
        }

        session.Viewers.Clear();
        session.Avatars.Clear();

        if (session.Map is { } map && !TerminatingOrDeleted(map))
            QueueDel(map);

        if (_prototypes.TryIndex(session.Game, out var game))
            EntityManager.RemoveComponents(console, game.GetRules(session.Mode));

        RemComp<ADTArenaSessionComponent>(console);

        if (!TryComp<ADTArenaConsoleComponent>(console, out var consoleComp))
            return;

        if (consoleComp.Tv is { } tv)
            UpdateTv(tv);

        SyncConsole((console, consoleComp));
    }

    public void Score(Entity<ADTArenaSessionComponent> session, ADTArenaTeam team, EntityUid? soundSource = null)
    {
        if (session.Comp.RoundOver || !_prototypes.TryIndex(session.Comp.Game, out var game))
            return;

        session.Comp.RoundOver = true;

        var key = game.Teamplay ? ADTArenaTeams.Side(team) : team;
        var score = session.Comp.Scores.GetValueOrDefault(key) + 1;
        session.Comp.Scores[key] = score;

        var name = game.Teamplay ? key.ToString().ToLowerInvariant() : ADTArenaTeams.Name(key);

        var source = soundSource;
        if (source == null && session.Comp.Avatars.TryGetValue(team, out var avatar))
            source = avatar;

        if (score >= game.WinScore)
        {
            session.Comp.Banner = Loc.GetString(game.Teamplay ? "adt-arena-banner-victory-side" : "adt-arena-banner-victory", ("team", name));
            session.Comp.EndAt = _timing.CurTime + TimeSpan.FromSeconds(4);

            if (source != null)
                _audio.PlayPvs(game.VictorySound, source.Value);
        }
        else
        {
            session.Comp.Banner = Loc.GetString(game.Teamplay ? "adt-arena-banner-point-side" : "adt-arena-banner-point", ("team", name));
            session.Comp.RegenAt = _timing.CurTime + game.RoundDelay;

            if (source != null)
                _audio.PlayPvs(game.ScoreSound, source.Value);
        }

        UpdateHud(session);

        if (TryComp<ADTArenaConsoleComponent>(session, out var console))
            SyncConsole((session.Owner, console));
    }

    public void FinishRound(Entity<ADTArenaSessionComponent> session, string banner)
    {
        if (session.Comp.RoundOver || !_prototypes.TryIndex(session.Comp.Game, out var game))
            return;

        session.Comp.RoundOver = true;
        session.Comp.Banner = banner;
        session.Comp.RegenAt = _timing.CurTime + game.RoundDelay;

        UpdateHud(session);
    }

    public void UpdateHud(Entity<ADTArenaSessionComponent> session)
    {
        _prototypes.TryIndex(session.Comp.Game, out var game);

        foreach (var (team, avatar) in session.Comp.Avatars)
        {
            if (!TryComp<ADTArenaAvatarComponent>(avatar, out var comp))
                continue;

            var info = new ADTArenaGetInfoEvent(team, string.Empty);
            RaiseLocalEvent(session, ref info);

            comp.Scores.Clear();

            foreach (var (key, value) in session.Comp.Scores)
            {
                comp.Scores[key] = value;
            }

            comp.Teamplay = game?.Teamplay ?? true;
            comp.WinScore = game?.WinScore ?? 0;
            comp.Banner = session.Comp.Banner;
            comp.Info = info.Info;
            Dirty(avatar, comp);
        }
    }

    public void SyncConsole(Entity<ADTArenaConsoleComponent> console)
    {
        if (TerminatingOrDeleted(console))
            return;

        var comp = console.Comp;
        TryComp<ADTArenaSessionComponent>(console, out var session);

        comp.HasPicture = HasPicture(console);
        comp.RunningGame = session?.Game;
        comp.RunningMode = session?.Mode ?? 0;
        comp.StartAt = session?.StartAt;
        comp.Playing.Clear();
        comp.Scores.Clear();

        if (session != null)
        {
            foreach (var team in session.Players.Keys)
            {
                comp.Playing.Add(team);
            }

            foreach (var (team, score) in session.Scores)
            {
                comp.Scores[team] = score;
            }
        }

        Dirty(console);
    }

    private void UpdateViewers()
    {
        var query = EntityQueryEnumerator<ADTArenaTvComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var tv, out var xform))
        {
            if (tv.Screen != ADTArenaTvScreen.Live || tv.Console is not { } console)
                continue;

            if (!TryComp<ADTArenaSessionComponent>(console, out var session) || session.Camera is not { } camera)
                continue;

            var tvPos = _transform.GetMapCoordinates(uid, xform);

            session.Viewers.RemoveWhere(viewer => viewer.Status == SessionStatus.Disconnected);
            foreach (var playerSession in _players.Sessions)
            {
                // Don't stream a second map to bystanders behind opaque walls.
                var watching = playerSession.AttachedEntity is { } attached &&
                    _transform.GetMapCoordinates(attached).InRange(tvPos, tv.ViewerRange) &&
                    (_ui.IsUiOpen(uid, ADTArenaTvUiKey.Key, attached) ||
                     _examine.InRangeUnOccluded(attached, tvPos, tv.ViewerRange));

                if (watching && session.Viewers.Add(playerSession))
                    _viewSubscriber.AddViewSubscriber(camera, playerSession);
                else if (!watching && session.Viewers.Remove(playerSession))
                    _viewSubscriber.RemoveViewSubscriber(camera, playerSession);
            }
        }
    }
}
