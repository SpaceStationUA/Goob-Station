// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Shared.GPS.Components;
using Content.Pirate.Shared.BluespaceArtillery;
using Content.Server.Chat.Systems;
using Content.Server.Explosion.EntitySystems;
// NOTE: in newer upstream versions this component lives in Content.Shared.Power.Components.
// If the line below does not compile, swap the namespace.
using Content.Server.Power.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Construction.Components;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Item;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics.Components;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.BluespaceArtillery;

public sealed class BluespaceArtillerySystem : EntitySystem
{
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private ISharedAdminLogManager _adminLog = default!;
    [Dependency] private ChatSystem _chat = default!;
    [Dependency] private ExplosionSystem _explosion = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private SharedAppearanceSystem _appearance = default!;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedMapSystem _map = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedToolSystem _tool = default!;
    [Dependency] private SharedTransformSystem _xform = default!;
    [Dependency] private SharedUserInterfaceSystem _ui = default!;

    private static readonly TimeSpan UiRefresh = TimeSpan.FromMilliseconds(500);

    /// <summary>How often an idle console refreshes its target list while somebody has the UI open.</summary>
    private static readonly TimeSpan IdleUiRefresh = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan PowerGrace = TimeSpan.FromSeconds(3);

    // Cannon footprint, in tiles relative to the old fusor tile.
    // East-facing: columns -4..+6, west-facing: columns -6..+4, rows -1..+1 (11 x 3 tiles).
    private const int EastMinDx = -4;
    private const int EastMaxDx = 6;
    private const int WestMinDx = -6;
    private const int WestMaxDx = 4;
    private const int Rows = 1; // rows -1..+1

    /// <summary>The muzzle is this many tiles ahead of the fusor tile (just past the sprite).</summary>
    private const int MuzzleDistance = 7;

    private const int MaxBeamTiles = 2000; // safety cap only: the beam runs to the edge of the grid

    private const string SplashEast = "BluespaceArtillerySplashEast";
    private const string SplashWest = "BluespaceArtillerySplashWest";
    private const string BeamProto = "BluespaceArtilleryBeam";
    private const string HolofanProto = "HoloFan"; // the beam passes through holofans
    private const string ImpactProto = "BluespaceArtilleryImpact";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BluespaceArtilleryPartComponent, InteractUsingEvent>(OnPartInteractUsing);

        SubscribeLocalEvent<BluespaceArtilleryCannonComponent, MapInitEvent>(OnCannonMapInit);
        SubscribeLocalEvent<BluespaceArtilleryCannonComponent, ComponentShutdown>(OnCannonShutdown);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, ComponentShutdown>(OnConsoleShutdown);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BsaAssembleMessage>(OnAssemble);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BsaFireBeaconMessage>(OnFireBeacon);
    }

    // ------------------------------------------------------------------
    // Linking with a multitool
    // ------------------------------------------------------------------

    private void OnPartInteractUsing(EntityUid uid, BluespaceArtilleryPartComponent part, InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, "Pulsing"))
            return;

        args.Handled = true;

        var buffer = EnsureComp<BluespaceArtilleryLinkBufferComponent>(args.Used);

        if (part.Role == BsaPartRole.Fusor)
        {
            buffer.Fusor = uid;
            Popup(uid, args.User, "bsa-link-buffered");
            return;
        }

        if (buffer.Fusor is not { } fusor || TerminatingOrDeleted(fusor))
        {
            Popup(uid, args.User, "bsa-link-no-buffer");
            return;
        }

        part.Fusor = fusor;
        Popup(uid, args.User, "bsa-link-done");
    }

    // ------------------------------------------------------------------
    // UI handlers
    // ------------------------------------------------------------------

    private void OnUiOpened(EntityUid uid, BluespaceArtilleryConsoleComponent console, BoundUIOpenedEvent args)
    {
        UpdateUi(uid, console, force: true);
    }

    private void OnConsoleShutdown(EntityUid uid, BluespaceArtilleryConsoleComponent console, ComponentShutdown args)
    {
        // The cannon itself stays; a rebuilt console can adopt it again.
        Unbind(uid, console, notify: false, updateUi: false);
    }

    private void OnCannonShutdown(EntityUid uid, BluespaceArtilleryCannonComponent comp, ComponentShutdown args)
    {
        _audio.Stop(comp.ChargeAudio);
        comp.ChargeAudio = null;
    }

    private void OnAssemble(EntityUid uid, BluespaceArtilleryConsoleComponent console, BsaAssembleMessage args)
    {
        var user = args.Actor;

        if (!_access.IsAllowed(user, uid))
        {
            Popup(uid, user, "bsa-error-access-denied");
            return;
        }

        if (console.Status != BsaStatus.Unassembled)
            return;

        // A valid kit next to the console always wins. Only when there is none is an already standing cannon
        // (e.g. after the console was rebuilt) re-linked.
        if (!TryFindParts(uid, console, out var gen, out var fus, out var bore, out var dir, out var error))
        {
            if (TryFindExistingCannon(uid, console, out var existing))
            {
                console.Cannon = existing;
                // Adopt the cannon's own state: a charge or cooldown in progress carries on.
                console.Status = TryComp<BluespaceArtilleryCannonComponent>(existing, out var existingComp)
                    ? existingComp.Phase
                    : BsaStatus.Idle;
                _popup.PopupEntity(Loc.GetString("bsa-assembled"), uid, user);
                UpdateUi(uid, console, force: true);
                return;
            }

            Popup(uid, user, error);
            return;
        }

        var grid = Transform(uid).GridUid!.Value;
        var origin = TilePos(fus);

        // The three machines turn into one big cannon.
        Del(gen);
        Del(fus);
        Del(bore);

        var center = origin + new Vector2i(dir.X, 0); // footprint centre: +1 east, -1 west
        var coords = new EntityCoordinates(grid, new Vector2(center.X + 0.5f, center.Y + 0.5f));
        var cannon = SpawnAtPosition(console.CannonPrototype, coords);

        // Make sure nobody can wrench it loose. (The prototype is not constructible either.)
        RemComp<AnchorableComponent>(cannon);
        _xform.AnchorEntity(cannon, Transform(cannon));

        var cannonComp = EnsureComp<BluespaceArtilleryCannonComponent>(cannon);
        cannonComp.OriginTile = origin;
        cannonComp.Direction = dir;
        _appearance.SetData(cannon, BsaCannonVisuals.Facing, dir.X > 0 ? BsaFacing.East : BsaFacing.West);

        console.Cannon = cannon;
        console.Status = BsaStatus.Idle;

        _popup.PopupEntity(Loc.GetString("bsa-assembled"), uid, user);
        UpdateUi(uid, console);
    }

    /// <summary>
    /// A cannon that appears already built (admin spawn, map) has no assembly data: take the direction from the
    /// prototype (east by default), work out the old fusor tile from where it stands and make it immovable.
    /// </summary>
    private void OnCannonMapInit(EntityUid uid, BluespaceArtilleryCannonComponent comp, MapInitEvent args)
    {
        if (comp.Direction.X == 0)
            comp.Direction = new Vector2i(1, 0);
        else
            comp.Direction = new Vector2i(comp.Direction.X > 0 ? 1 : -1, 0);

        var xform = Transform(uid);
        if (xform.GridUid is { } grid)
        {
            var local = xform.LocalPosition;
            // The footprint centre is one tile ahead of the fusor.
            comp.OriginTile = new Vector2i((int) MathF.Floor(local.X) - comp.Direction.X, (int) MathF.Floor(local.Y));

            RemComp<AnchorableComponent>(uid);
            if (!xform.Anchored)
                _xform.AnchorEntity(uid, xform);
        }

        _appearance.SetData(uid, BsaCannonVisuals.Facing, comp.Direction.X > 0 ? BsaFacing.East : BsaFacing.West);
    }

    private void OnFireBeacon(EntityUid uid, BluespaceArtilleryConsoleComponent console, BsaFireBeaconMessage args)
    {
        var user = args.Actor;

        // The client only sends an entity id; the server decides whether it is a valid target right now
        // (a locator, or a GPS whose Visibility is on).
        if (!TryResolveTarget(GetEntity(args.Target), out var label, out var target))
        {
            Popup(uid, user, "bsa-error-bad-target");
            return;
        }

        StartCharge(uid, console, user, target, label, args.Mode);
    }

    /// <summary>
    /// Turns an entity into a shootable target. Valid targets are:
    /// <list type="bullet">
    /// <item>a BSA target locator (<see cref="BluespaceArtilleryTrackableComponent"/>), always on;</item>
    /// <item>any Goobstation GPS (<see cref="GPSComponent"/>) whose Visibility is switched on, listed under its designation.</item>
    /// </list>
    /// </summary>
    private bool TryResolveTarget(EntityUid target, out string label, out MapCoordinates coordinates)
    {
        label = string.Empty;
        coordinates = default;

        if (TerminatingOrDeleted(target))
            return false;

        if (TryComp<BluespaceArtilleryTrackableComponent>(target, out var trackable) && trackable.Enabled)
        {
            label = string.IsNullOrWhiteSpace(trackable.Label) ? Name(target) : trackable.Label;
        }
        else if (TryComp<GPSComponent>(target, out var gps) && gps.Enabled)
        {
            label = string.IsNullOrWhiteSpace(gps.GpsName) ? Name(target) : gps.GpsName;
        }
        else
        {
            return false;
        }

        coordinates = _xform.GetMapCoordinates(target);
        return coordinates.MapId != MapId.Nullspace;
    }

    // ------------------------------------------------------------------
    // Assembly
    // ------------------------------------------------------------------

    private bool TryFindExistingCannon(EntityUid console, BluespaceArtilleryConsoleComponent comp, out EntityUid cannon)
    {
        cannon = default;
        var consoleXform = Transform(console);
        if (consoleXform.GridUid is not { } grid)
            return false;

        var query = EntityQueryEnumerator<BluespaceArtilleryCannonComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var xform))
        {
            if (xform.GridUid != grid)
                continue;

            if ((xform.LocalPosition - consoleXform.LocalPosition).Length() > comp.AssembleRange)
                continue;

            cannon = uid;
            return true;
        }

        return false;
    }

    private bool TryFindParts(
        EntityUid console,
        BluespaceArtilleryConsoleComponent comp,
        out EntityUid generator,
        out EntityUid fusor,
        out EntityUid bore,
        out Vector2i direction,
        out string error)
    {
        generator = fusor = bore = default;
        direction = default;
        error = string.Empty;

        var consoleXform = Transform(console);
        if (consoleXform.GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
        {
            error = "bsa-error-no-grid";
            return false;
        }

        EntityUid? gen = null, fus = null, bor = null;
        var query = EntityQueryEnumerator<BluespaceArtilleryPartComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var part, out var xform))
        {
            if (xform.GridUid != grid || !xform.Anchored)
                continue;

            if ((xform.LocalPosition - consoleXform.LocalPosition).Length() > comp.AssembleRange)
                continue;

            switch (part.Role)
            {
                case BsaPartRole.Generator:
                    if (gen != null) { error = "bsa-error-duplicate-part"; return false; }
                    gen = uid;
                    break;
                case BsaPartRole.Fusor:
                    if (fus != null) { error = "bsa-error-duplicate-part"; return false; }
                    fus = uid;
                    break;
                case BsaPartRole.Bore:
                    if (bor != null) { error = "bsa-error-duplicate-part"; return false; }
                    bor = uid;
                    break;
            }
        }

        if (gen is not { } g || fus is not { } f || bor is not { } b)
        {
            error = "bsa-error-missing-part";
            return false;
        }

        if (Comp<BluespaceArtilleryPartComponent>(g).Fusor != f ||
            Comp<BluespaceArtilleryPartComponent>(b).Fusor != f)
        {
            error = "bsa-error-not-linked";
            return false;
        }

        // Generator -> fusor -> bore: three adjacent tiles in a horizontal line (the sprite faces east or west).
        var d1 = TilePos(f) - TilePos(g);
        var d2 = TilePos(b) - TilePos(f);
        if (d1 != d2 || d1.Y != 0 || Math.Abs(d1.X) != 1)
        {
            error = "bsa-error-alignment";
            return false;
        }

        if (!TryComp<ApcPowerReceiverComponent>(f, out var receiver) || !receiver.Powered)
        {
            error = "bsa-error-no-power";
            return false;
        }

        if (!CheckFootprint(grid, gridComp, TilePos(f), d1.X, g, f, b, out error))
            return false;

        generator = g;
        fusor = f;
        bore = b;
        direction = d1;
        return true;
    }

    /// <summary>The whole 11x3 area must have floor and nothing solid (except the three machines).</summary>
    private bool CheckFootprint(
        EntityUid grid,
        MapGridComponent gridComp,
        Vector2i origin,
        int dirX,
        EntityUid gen,
        EntityUid fus,
        EntityUid bore,
        out string error)
    {
        error = string.Empty;

        var minDx = dirX > 0 ? EastMinDx : WestMinDx;
        var maxDx = dirX > 0 ? EastMaxDx : WestMaxDx;

        for (var dx = minDx; dx <= maxDx; dx++)
        {
            for (var dy = -Rows; dy <= Rows; dy++)
            {
                var tile = origin + new Vector2i(dx, dy);
                if (!_map.TryGetTileRef(grid, gridComp, tile, out var tileRef) || tileRef.Tile.IsEmpty)
                {
                    error = "bsa-error-no-floor";
                    return false;
                }
            }
        }

        // Solid entities (walls, machines, mobs...) inside the footprint.
        var centerDx = (minDx + maxDx) / 2f;
        var localCenter = new Vector2(origin.X + centerDx + 0.5f, origin.Y + 0.5f);
        var worldCenter = _xform.ToMapCoordinates(new EntityCoordinates(grid, localCenter));
        var size = new Vector2(maxDx - minDx + 1, Rows * 2 + 1);
        var box = new Box2Rotated(
            Box2.CenteredAround(worldCenter.Position, size),
            _xform.GetWorldRotation(grid),
            worldCenter.Position);

        const LookupFlags flags = LookupFlags.Uncontained;
        foreach (var ent in _lookup.GetEntitiesIntersecting(worldCenter.MapId, box, flags))
        {
            if (ent == gen || ent == fus || ent == bore)
                continue;

            if (TryComp<PhysicsComponent>(ent, out var physics) && physics.CanCollide && physics.Hard)
            {
                error = "bsa-error-blocked";
                return false;
            }
        }

        return true;
    }

    private Vector2i TilePos(EntityUid uid)
    {
        var p = Transform(uid).LocalPosition;
        return new Vector2i((int) MathF.Floor(p.X), (int) MathF.Floor(p.Y));
    }

    private bool IsValidCannon(EntityUid? cannon)
    {
        return cannon is { } e && !TerminatingOrDeleted(e) && HasComp<BluespaceArtilleryCannonComponent>(e);
    }

    /// <summary>
    /// Detaches a console from its cannon. The cannon keeps its own state (charge, cooldown, sound), so a
    /// console that is rebuilt just picks it up again.
    /// </summary>
    private void Unbind(EntityUid uid, BluespaceArtilleryConsoleComponent console, bool notify, bool updateUi)
    {
        console.Cannon = null;
        console.Status = BsaStatus.Unassembled;

        if (notify)
            _popup.PopupEntity(Loc.GetString("bsa-disassembled"), uid);

        if (updateUi)
            UpdateUi(uid, console);
    }

    /// <summary>Copies the cannon's phase to every console linked to it and refreshes their screens.</summary>
    private void RefreshConsoles(EntityUid cannon)
    {
        var phase = TryComp<BluespaceArtilleryCannonComponent>(cannon, out var comp) ? comp.Phase : BsaStatus.Idle;
        var query = EntityQueryEnumerator<BluespaceArtilleryConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (console.Cannon != cannon)
                continue;

            console.Status = phase;
            UpdateUi(uid, console);
        }
    }

    // ------------------------------------------------------------------
    // Charging and firing
    // ------------------------------------------------------------------

    private void StartCharge(
        EntityUid uid,
        BluespaceArtilleryConsoleComponent console,
        EntityUid user,
        MapCoordinates target,
        string label,
        BsaFireMode mode)
    {
        if (!_cfg.GetCVar(BluespaceArtilleryCVars.Enabled))
        {
            Popup(uid, user, "bsa-error-disabled");
            return;
        }

        if (!_access.IsAllowed(user, uid))
        {
            Popup(uid, user, "bsa-error-access-denied");
            return;
        }

        if (!IsValidCannon(console.Cannon) ||
            !TryComp<BluespaceArtilleryCannonComponent>(console.Cannon, out var cannonComp) ||
            cannonComp.Phase != BsaStatus.Idle)
        {
            Popup(uid, user, "bsa-error-not-ready");
            return;
        }

        var cannon = console.Cannon!.Value;
        if (!TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) || !receiver.Powered)
        {
            Popup(uid, user, "bsa-error-cannon-no-power");
            return;
        }

        // Validate the explosion settings before any charge is spent: QueueExplosion silently does nothing
        // for a non-positive intensity or slope, which would burn the shot with no blast.
        var sniper = mode == BsaFireMode.Sniper;
        var total = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperTotalIntensity : BluespaceArtilleryCVars.ExplosionTotalIntensity);
        var slope = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperSlope : BluespaceArtilleryCVars.ExplosionSlope);
        var maxTile = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperMaxTileIntensity : BluespaceArtilleryCVars.ExplosionMaxTileIntensity);
        if (total <= 0f || slope <= 0f || maxTile <= 0f)
        {
            Popup(uid, user, "bsa-error-bad-config");
            return;
        }

        var cur = _timing.CurTime;
        cannonComp.PendingTarget = target;
        cannonComp.PendingUser = user;
        cannonComp.PendingLabel = label;
        cannonComp.PendingMode = mode;
        cannonComp.PendingExplosionType = _cfg.GetCVar(BluespaceArtilleryCVars.ExplosionType);
        cannonComp.PendingTotal = total;
        cannonComp.PendingSlope = slope;
        cannonComp.PendingMax = maxTile;
        cannonComp.PowerLostAt = null;
        cannonComp.Phase = BsaStatus.Charging;
        cannonComp.BeamFired = false;
        cannonComp.ChargeStart = cur;
        cannonComp.ChargeEnd = cur + TimeSpan.FromSeconds(_cfg.GetCVar(BluespaceArtilleryCVars.ChargeTime));

        cannonComp.BaseLoad = receiver.Load;
        receiver.Load = cannonComp.ChargingLoad;

        // The sound starts now and its climax is the shot (charge_time defaults to 14.7 s).
        // Heard by every connected player, on any map; volume comes from the sound's params in the prototype.
        var played = _audio.PlayGlobal(console.ChargeSound, Filter.Broadcast(), false);
        cannonComp.ChargeAudio = played?.Entity;

        _adminLog.Add(LogType.Explosion, LogImpact.Extreme,
            $"{ToPrettyString(user):user} started charging the Novaliss Cannon {ToPrettyString(cannon):cannon} from {ToPrettyString(uid):console}, target {label} at {target}, mode {mode}");

        if (_cfg.GetCVar(BluespaceArtilleryCVars.Announce))
        {
            _chat.DispatchStationAnnouncement(
                cannon,
                Loc.GetString("bsa-announce-charge"),
                sender: Loc.GetString("bsa-announce-sender"),
                playDefaultSound: false,
                colorOverride: Color.Orange);
        }

        RefreshConsoles(cannon);
    }

    private void AbortCharge(EntityUid cannon, BluespaceArtilleryCannonComponent comp, string reason)
    {
        RestoreLoad(cannon, comp);
        _audio.Stop(comp.ChargeAudio);
        comp.ChargeAudio = null;
        comp.PendingTarget = null;
        comp.PendingUser = null;
        comp.BeamFired = false;
        comp.Phase = BsaStatus.Idle;

        _popup.PopupEntity(Loc.GetString(reason), cannon);

        RefreshConsoles(cannon);
    }

    private void Fire(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        var cur = _timing.CurTime;
        var target = comp.PendingTarget;
        var user = comp.PendingUser;
        var label = comp.PendingLabel;
        var mode = comp.PendingMode;

        RestoreLoad(cannon, comp);

        comp.ChargeAudio = null; // let the sound play out its tail
        comp.BeamFired = false;
        comp.PendingTarget = null;
        comp.PendingUser = null;
        comp.Phase = BsaStatus.Cooldown;
        comp.CooldownEnd = cur + TimeSpan.FromSeconds(_cfg.GetCVar(BluespaceArtilleryCVars.Cooldown));

        if (target is not { } targetCoords)
        {
            RefreshConsoles(cannon);
            return;
        }

        // The beam has already left and gone; now the blast lands.
        Spawn(ImpactProto, targetCoords);

        _explosion.QueueExplosion(
            targetCoords,
            comp.PendingExplosionType,
            comp.PendingTotal,
            comp.PendingSlope,
            comp.PendingMax,
            user);

        var who = user is { } u && !TerminatingOrDeleted(u) ? ToPrettyString(u).ToString() : "unknown";
        _adminLog.Add(LogType.Explosion, LogImpact.Extreme,
            $"{who} fired the Novaliss Cannon {ToPrettyString(cannon):cannon} at {label} ({targetCoords}), mode {mode}");

        if (_cfg.GetCVar(BluespaceArtilleryCVars.Announce))
        {
            _chat.DispatchStationAnnouncement(
                cannon,
                Loc.GetString("bsa-announce-fire", ("target", label)),
                sender: Loc.GetString("bsa-announce-sender"),
                playDefaultSound: false,
                colorOverride: Color.Red);
        }

        RefreshConsoles(cannon);
    }

    /// <summary>Muzzle splash and the beam along the barrel to the edge of the grid; the beam destroys what it crosses.</summary>
    private void FireBeam(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        if (Transform(cannon).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return;

        var dirX = comp.Direction.X >= 0 ? 1 : -1;
        var muzzleTile = comp.OriginTile + new Vector2i(dirX * MuzzleDistance, 0);
        SpawnAtPosition(dirX > 0 ? SplashEast : SplashWest, TileCenter(grid, muzzleTile, comp.BeamOffsetY));

        var aabb = gridComp.LocalAABB;
        var beamTiles = new List<Vector2>();
        for (var i = 1; i <= MaxBeamTiles; i++)
        {
            var tile = muzzleTile + new Vector2i(dirX * i, 0);
            var local = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);
            if (!aabb.Contains(local))
                break;

            beamTiles.Add(local + new Vector2(0f, comp.BeamOffsetY));
        }

        // The beam destroys everything in its path, silently: no explosion, no gibs, just deletion.
        DisintegrateAlongBeam(grid, cannon, beamTiles);

        foreach (var local in beamTiles)
        {
            var beam = SpawnAtPosition(BeamProto, new EntityCoordinates(grid, local));
            // The beam sprite is vertical, the barrel is horizontal.
            _xform.SetLocalRotation(beam, Angle.FromDegrees(90));
        }
    }

    private void DisintegrateAlongBeam(EntityUid grid, EntityUid cannon, List<Vector2> tiles)
    {
        var victims = new HashSet<EntityUid>();
        foreach (var local in tiles)
        {
            var coords = new EntityCoordinates(grid, local);
            foreach (var ent in _lookup.GetEntitiesInRange(coords, 0.49f, LookupFlags.Uncontained))
            {
                victims.Add(ent);
            }
        }

        foreach (var ent in victims)
        {
            if (ent == grid || ent == cannon || TerminatingOrDeleted(ent))
                continue;

            // Never delete the grid, the map, the cannon or its console, or observers.
            if (HasComp<MapGridComponent>(ent) || HasComp<MapComponent>(ent) ||
                HasComp<BluespaceArtilleryCannonComponent>(ent) ||
                HasComp<BluespaceArtilleryConsoleComponent>(ent) ||
                HasComp<GhostComponent>(ent) ||
                HasComp<ItemComponent>(ent) || // loose items lying in the beam's path are spared
                MetaData(ent).EntityPrototype?.ID == HolofanProto)
            {
                continue;
            }

            QueueDel(ent);
        }
    }

    private static EntityCoordinates TileCenter(EntityUid grid, Vector2i tile, float offsetY = 0f)
    {
        return new EntityCoordinates(grid, new Vector2(tile.X + 0.5f, tile.Y + 0.5f + offsetY));
    }

    private void RestoreLoad(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        if (TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) && comp.BaseLoad > 0f)
            receiver.Load = comp.BaseLoad;
    }

    // ------------------------------------------------------------------
    // Update loop
    // ------------------------------------------------------------------

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var cur = _timing.CurTime;

        // The firing sequence belongs to the cannon, whatever happens to the consoles.
        var cannons = EntityQueryEnumerator<BluespaceArtilleryCannonComponent>();
        while (cannons.MoveNext(out var cannon, out var comp))
        {
            switch (comp.Phase)
            {
                case BsaStatus.Charging:
                    var powered = TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) && receiver.Powered;

                    // Switched off by an admin before the beam is out: stop the charge.
                    if (!comp.BeamFired && !_cfg.GetCVar(BluespaceArtilleryCVars.Enabled))
                    {
                        AbortCharge(cannon, comp, "bsa-error-disabled");
                        break;
                    }

                    // The grace period counts from the start of the outage, not from the start of the charge.
                    if (powered)
                    {
                        comp.PowerLostAt = null;
                    }
                    else
                    {
                        comp.PowerLostAt ??= cur;

                        // Once the beam is out the shot is committed, power or not.
                        if (!comp.BeamFired && cur - comp.PowerLostAt.Value > PowerGrace)
                        {
                            AbortCharge(cannon, comp, "bsa-fizzle-no-power");
                            break;
                        }
                    }

                    if (!comp.BeamFired && cur >= comp.ChargeEnd)
                    {
                        // The sound reaches its climax: the beam leaves the muzzle, the blast waits until it is gone.
                        comp.BeamFired = true;
                        comp.ImpactTime = cur + TimeSpan.FromSeconds(comp.ImpactDelay);
                        FireBeam(cannon, comp);
                        break;
                    }

                    if (comp.BeamFired && cur >= comp.ImpactTime)
                        Fire(cannon, comp);

                    break;

                case BsaStatus.Cooldown:
                    if (cur >= comp.CooldownEnd)
                    {
                        comp.Phase = BsaStatus.Idle;
                        RefreshConsoles(cannon);
                    }

                    break;
            }
        }

        var query = EntityQueryEnumerator<BluespaceArtilleryConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (console.Status == BsaStatus.Unassembled)
                continue;

            // Someone deleted the cannon.
            if (!IsValidCannon(console.Cannon))
            {
                Unbind(uid, console, notify: true, updateUi: true);
                continue;
            }

            if (TryComp<BluespaceArtilleryCannonComponent>(console.Cannon, out var linked))
                console.Status = linked.Phase;

            // While charging or cooling down the progress changes constantly. Otherwise refresh only when
            // somebody is looking at the console, so a GPS that gets switched on (or moves) updates the list.
            if (cur >= console.NextUiUpdate)
            {
                // A closed console needs nothing: OnUiOpened sends the current state when someone opens it.
                if (_ui.IsUiOpen(uid, BsaUiKey.Key))
                {
                    var busy = console.Status is BsaStatus.Charging or BsaStatus.Cooldown;
                    console.NextUiUpdate = cur + (busy ? UiRefresh : IdleUiRefresh);
                    UpdateUi(uid, console, force: true);
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // UI state
    // ------------------------------------------------------------------

    private void UpdateUi(EntityUid uid, BluespaceArtilleryConsoleComponent console, bool force = false)
    {
        // No point scanning locators and GPS and sorting them for a screen nobody is looking at.
        if (!force && !_ui.IsUiOpen(uid, BsaUiKey.Key))
            return;

        var cur = _timing.CurTime;
        var state = new BsaConsoleBoundUserInterfaceState { Status = console.Status };

        TryComp<BluespaceArtilleryCannonComponent>(console.Cannon, out var cannonComp);

        if (cannonComp != null && console.Status == BsaStatus.Charging)
        {
            var total = (cannonComp.ChargeEnd - cannonComp.ChargeStart).TotalSeconds;
            var elapsed = (cur - cannonComp.ChargeStart).TotalSeconds;
            state.ChargeProgress = total <= 0 ? 1f : (float) Math.Clamp(elapsed / total, 0, 1);
        }

        if (cannonComp != null && console.Status == BsaStatus.Cooldown)
            state.CooldownRemaining = (float) Math.Max(0, (cannonComp.CooldownEnd - cur).TotalSeconds);

        if (cannonComp != null)
        {
            state.CannonTile = cannonComp.OriginTile;
            state.Direction = cannonComp.Direction;
        }

        AddTargets(state);

        _ui.SetUiState(uid, BsaUiKey.Key, state);
    }

    /// <summary>Fills the console's target list: BSA locators plus every GPS whose Visibility is on.</summary>
    private void AddTargets(BsaConsoleBoundUserInterfaceState state)
    {
        var seen = new HashSet<EntityUid>();

        var locators = EntityQueryEnumerator<BluespaceArtilleryTrackableComponent>();
        while (locators.MoveNext(out var locatorUid, out _))
        {
            AddTarget(state, seen, locatorUid);
        }

        var gpsDevices = EntityQueryEnumerator<GPSComponent>();
        while (gpsDevices.MoveNext(out var gpsUid, out _))
        {
            AddTarget(state, seen, gpsUid);
        }

        // A stable order keeps the rows from jumping around in the window.
        state.Beacons.Sort((a, b) => string.Compare(a.Label, b.Label, StringComparison.CurrentCultureIgnoreCase));
    }

    private void AddTarget(BsaConsoleBoundUserInterfaceState state, HashSet<EntityUid> seen, EntityUid uid)
    {
        if (!seen.Add(uid) || !TryResolveTarget(uid, out var label, out var coordinates))
            return;

        state.Beacons.Add(new BsaBeaconEntry(
            GetNetEntity(uid),
            label,
            $"{(int) coordinates.Position.X}, {(int) coordinates.Position.Y}"));
    }

    private void Popup(EntityUid source, EntityUid user, string locKey)
    {
        _popup.PopupEntity(Loc.GetString(locKey), source, user);
    }
}
