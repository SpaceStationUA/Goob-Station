// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Collections.Generic;
using System.Numerics;
using Content.Goobstation.Shared.GPS.Components;
using Content.Pirate.Shared.BluespaceArtillery;
using Content.Server.Chat.Systems;
using Content.Server.Explosion.EntitySystems;

using Content.Server.Power.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Administration.Logs;
using Content.Shared.Construction.Components;
using Content.Shared.Database;
using Content.Shared.Emag.Systems;
using Content.Shared.Explosion;
using Content.Shared.Ghost;
using Content.Shared.Item;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Tools;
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
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.BluespaceArtillery;

public sealed partial class BluespaceArtillerySystem : EntitySystem
{
    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private EmagSystem _emag = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPrototypeManager _proto = default!;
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

    private static readonly ProtoId<ToolQualityPrototype> PulsingQuality = "Pulsing";

    private static readonly TimeSpan UiRefresh = TimeSpan.FromMilliseconds(500);

    private static readonly TimeSpan IdleUiRefresh = TimeSpan.FromSeconds(1);

    private static readonly TimeSpan PowerGrace = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan PowerSettleTime = TimeSpan.FromSeconds(1);

    private const int EastMinDx = -4;
    private const int EastMaxDx = 6;
    private const int WestMinDx = -6;
    private const int WestMaxDx = 4;
    private const int Rows = 1;

    private const int MuzzleDistance = 7;

    private const int MaxBeamTiles = 2000;

    private const int SpaceBeamTiles = 80;

    private const string BeamProto = "BluespaceArtilleryBeam";
    private const string HolofanProto = "HoloFan";
    private const string ImpactProto = "BluespaceArtilleryImpact";

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BluespaceArtilleryPartComponent, InteractUsingEvent>(OnPartInteractUsing);
        SubscribeLocalEvent<BluespaceArtilleryCannonComponent, InteractUsingEvent>(OnCannonInteractUsing);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, InteractUsingEvent>(OnConsoleInteractUsing);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, GotEmaggedEvent>(OnConsoleEmagged);

        SubscribeLocalEvent<BluespaceArtilleryCannonComponent, MapInitEvent>(OnCannonMapInit);
        SubscribeLocalEvent<BluespaceArtilleryCannonComponent, ComponentShutdown>(OnCannonShutdown);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BoundUIOpenedEvent>(OnUiOpened);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BsaAssembleMessage>(OnAssemble);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BsaFireBeaconMessage>(OnFireBeacon);
        SubscribeLocalEvent<BluespaceArtilleryConsoleComponent, BsaChangeOffsetMessage>(OnSetOffset);
    }

    private void OnPartInteractUsing(EntityUid uid, BluespaceArtilleryPartComponent part, InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, PulsingQuality))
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

    private void OnCannonInteractUsing(EntityUid uid, BluespaceArtilleryCannonComponent cannon, InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, PulsingQuality))
            return;

        args.Handled = true;

        var buffer = EnsureComp<BluespaceArtilleryLinkBufferComponent>(args.Used);
        buffer.Cannon = uid;
        Popup(uid, args.User, "bsa-link-cannon-buffered");
    }

    private void OnConsoleInteractUsing(EntityUid uid, BluespaceArtilleryConsoleComponent console, InteractUsingEvent args)
    {
        if (args.Handled || !_tool.HasQuality(args.Used, PulsingQuality))
            return;

        if (!TryComp<BluespaceArtilleryLinkBufferComponent>(args.Used, out var buffer) ||
            buffer.Cannon is not { } cannon)
        {
            return;
        }

        args.Handled = true;

        if (!IsValidCannon(cannon))
        {
            buffer.Cannon = null;
            Popup(uid, args.User, "bsa-link-cannon-no-buffer");
            return;
        }

        if (!_access.IsAllowed(args.User, uid))
        {
            Popup(uid, args.User, "bsa-error-access-denied");
            return;
        }

        if (console.Cannons.Remove(cannon))
        {
            Popup(uid, args.User, "bsa-link-cannon-removed");
            UpdateUi(uid, console, force: true);
            return;
        }

        var consoleXform = Transform(uid);
        var cannonXform = Transform(cannon);
        if (consoleXform.GridUid == null || consoleXform.GridUid != cannonXform.GridUid ||
            (consoleXform.LocalPosition - cannonXform.LocalPosition).Length() > console.LinkRange)
        {
            Popup(uid, args.User, "bsa-link-cannon-far");
            return;
        }

        if (console.Cannons.Count >= console.MaxCannons)
        {
            Popup(uid, args.User, "bsa-link-cannon-limit");
            return;
        }

        console.Cannons.Add(cannon);
        Popup(uid, args.User, "bsa-link-cannon-done");
        UpdateUi(uid, console, force: true);
    }

    private void OnConsoleEmagged(EntityUid uid, BluespaceArtilleryConsoleComponent console, ref GotEmaggedEvent args)
    {
        if (!_emag.CompareFlag(args.Type, EmagType.Interaction))
            return;

        if (!TryComp<AccessReaderComponent>(uid, out var reader) || !reader.Enabled)
            return;

        _access.SetActive((uid, reader), false);
        args.Handled = true;
    }

    private bool IsLinkedTo(BluespaceArtilleryConsoleComponent console, EntityUid cannon)
    {
        return console.Cannons.Contains(cannon);
    }

    private void OnUiOpened(EntityUid uid, BluespaceArtilleryConsoleComponent console, BoundUIOpenedEvent args)
    {
        UpdateUi(uid, console, force: true);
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

        console.Cannons.RemoveAll(c => !IsValidCannon(c));

        if (console.Cannons.Count >= console.MaxCannons)
        {
            Popup(uid, user, "bsa-error-max-cannons");
            return;
        }

        if (!TryFindParts(uid, console, out var gen, out var fus, out var bore, out var dir, out var error))
        {
            if (error == "bsa-error-missing-part" && TryFindExistingCannon(uid, console, out var existing))
            {
                console.Cannons.Add(existing);
                Popup(uid, user, "bsa-link-cannon-done");
                UpdateUi(uid, console, force: true);
                return;
            }

            Popup(uid, user, error);
            return;
        }

        var grid = Transform(uid).GridUid!.Value;
        var origin = TilePos(fus);

        Del(gen);
        Del(fus);
        Del(bore);

        var center = origin + new Vector2i(dir.X, 0);
        var coords = new EntityCoordinates(grid, new Vector2(center.X + 0.5f, center.Y + 0.5f));
        var cannon = SpawnAtPosition(console.CannonPrototype, coords);

        RemComp<AnchorableComponent>(cannon);
        _xform.AnchorEntity(cannon, Transform(cannon));

        var cannonComp = EnsureComp<BluespaceArtilleryCannonComponent>(cannon);
        cannonComp.OriginTile = origin;
        cannonComp.Direction = dir;
        _appearance.SetData(cannon, BsaCannonVisuals.Facing, dir.X > 0 ? BsaFacing.East : BsaFacing.West);

        console.Cannons.Add(cannon);

        _popup.PopupEntity(Loc.GetString("bsa-assembled"), uid, user);
        UpdateUi(uid, console, force: true);
    }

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

            comp.OriginTile = new Vector2i((int) MathF.Floor(local.X) - comp.Direction.X, (int) MathF.Floor(local.Y));

            RemComp<AnchorableComponent>(uid);
            if (!xform.Anchored)
                _xform.AnchorEntity(uid, xform);
        }

        _appearance.SetData(uid, BsaCannonVisuals.Facing, comp.Direction.X > 0 ? BsaFacing.East : BsaFacing.West);
    }

    private void OnSetOffset(EntityUid uid, BluespaceArtilleryConsoleComponent console, BsaChangeOffsetMessage args)
    {
        var user = args.Actor;
        var cannon = GetEntity(args.Cannon);

        if (!_access.IsAllowed(user, uid))
        {
            Popup(uid, user, "bsa-error-access-denied");
            return;
        }

        if (!IsValidCannon(cannon) || !IsLinkedTo(console, cannon) ||
            !TryComp<BluespaceArtilleryCannonComponent>(cannon, out var comp) ||
            comp.Phase != BsaStatus.Idle)
        {
            Popup(uid, user, "bsa-error-not-ready");
            return;
        }

        if (args.Reset)
        {
            comp.OffsetX = 0;
            comp.OffsetY = 0;
        }
        else
        {
            comp.OffsetX = Math.Clamp(comp.OffsetX + Math.Clamp(args.DeltaX, -BsaOffset.Max, BsaOffset.Max), -BsaOffset.Max, BsaOffset.Max);
            comp.OffsetY = Math.Clamp(comp.OffsetY + Math.Clamp(args.DeltaY, -BsaOffset.Max, BsaOffset.Max), -BsaOffset.Max, BsaOffset.Max);
        }

        RefreshConsoles(cannon);
    }

    private void OnFireBeacon(EntityUid uid, BluespaceArtilleryConsoleComponent console, BsaFireBeaconMessage args)
    {
        var user = args.Actor;

        if (!TryResolveTarget(GetEntity(args.Target), out var label, out var target))
        {
            Popup(uid, user, "bsa-error-bad-target");
            return;
        }

        StartCharge(uid, console, GetEntity(args.Cannon), user, target, label, args.Mode);
    }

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

            if (comp.Cannons.Contains(uid))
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

    private void RefreshConsoles(EntityUid cannon)
    {
        var query = EntityQueryEnumerator<BluespaceArtilleryConsoleComponent>();
        while (query.MoveNext(out var uid, out var console))
        {
            if (IsLinkedTo(console, cannon))
                UpdateUi(uid, console);
        }
    }

    private void StartCharge(
        EntityUid uid,
        BluespaceArtilleryConsoleComponent console,
        EntityUid cannon,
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

        if (!IsValidCannon(cannon) || !IsLinkedTo(console, cannon) ||
            !TryComp<BluespaceArtilleryCannonComponent>(cannon, out var cannonComp) ||
            cannonComp.Phase != BsaStatus.Idle)
        {
            Popup(uid, user, "bsa-error-not-ready");
            return;
        }

        if (!TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) || !receiver.Powered)
        {
            Popup(uid, user, "bsa-error-cannon-no-power");
            return;
        }

        var sniper = mode == BsaFireMode.Sniper;
        var total = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperTotalIntensity : BluespaceArtilleryCVars.ExplosionTotalIntensity);
        var slope = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperSlope : BluespaceArtilleryCVars.ExplosionSlope);
        var maxTile = _cfg.GetCVar(sniper ? BluespaceArtilleryCVars.SniperMaxTileIntensity : BluespaceArtilleryCVars.ExplosionMaxTileIntensity);
        var explosionType = _cfg.GetCVar(BluespaceArtilleryCVars.ExplosionType);
        if (total <= 0f || slope <= 0f || maxTile <= 0f || !_proto.HasIndex<ExplosionPrototype>(explosionType))
        {
            Popup(uid, user, "bsa-error-bad-config");
            return;
        }

        var gridRot = Transform(cannon).GridUid is { } cannonGrid ? _xform.GetWorldRotation(cannonGrid) : Angle.Zero;
        target = new MapCoordinates(
            target.Position + gridRot.RotateVec(new Vector2(cannonComp.OffsetX, cannonComp.OffsetY)),
            target.MapId);

        var cur = _timing.CurTime;
        cannonComp.PendingTarget = target;
        cannonComp.PendingUser = user;
        cannonComp.PendingLabel = label;
        cannonComp.PendingMode = mode;
        cannonComp.PendingExplosionType = explosionType;
        cannonComp.PendingTotal = total;
        cannonComp.PendingSlope = slope;
        cannonComp.PendingMax = maxTile;
        cannonComp.PowerLostAt = null;
        cannonComp.Phase = BsaStatus.Charging;
        cannonComp.BeamFired = false;
        cannonComp.ChargeStart = cur;
        cannonComp.ChargeEnd = cur + TimeSpan.FromSeconds(_cfg.GetCVar(BluespaceArtilleryCVars.ChargeTime));

        cannonComp.BaseLoad = receiver.Load;

        var played = _audio.PlayGlobal(console.ChargeSound, Filter.Broadcast(), false);
        cannonComp.ChargeAudio = played?.Entity;

        _adminLog.Add(LogType.Explosion, LogImpact.Extreme,
            $"{ToPrettyString(user):user} started charging the Novaliss Cannon {ToPrettyString(cannon):cannon} from {ToPrettyString(uid):console}, target {label} at {target} (offset {cannonComp.OffsetX}, {cannonComp.OffsetY}), mode {mode}");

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

        comp.ChargeAudio = null;
        comp.BeamFired = false;
        comp.PendingTarget = null;
        comp.PendingUser = null;
        comp.Phase = BsaStatus.Cooldown;
        comp.CooldownEnd = cur + TimeSpan.FromSeconds(_cfg.GetCVar(BluespaceArtilleryCVars.Cooldown));

        if (target is not { } targetCoords || !_map.MapExists(targetCoords.MapId))
        {
            RefreshConsoles(cannon);
            return;
        }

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

    private Vector2i CurrentOrigin(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        var dirX = comp.Direction.X >= 0 ? 1 : -1;
        var local = Transform(cannon).LocalPosition;
        comp.OriginTile = new Vector2i((int) MathF.Floor(local.X) - dirX, (int) MathF.Floor(local.Y));
        return comp.OriginTile;
    }

    private void FireBeam(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        if (Transform(cannon).GridUid is not { } grid || !TryComp<MapGridComponent>(grid, out var gridComp))
            return;

        var dirX = comp.Direction.X >= 0 ? 1 : -1;

        var muzzleTile = CurrentOrigin(cannon, comp) + new Vector2i(dirX * MuzzleDistance, 0);

        var aabb = gridComp.LocalAABB;
        var gridBeam = new List<Vector2>();
        var spaceBeam = new List<Vector2>();
        var pastEdge = 0;
        for (var i = 1; i <= MaxBeamTiles; i++)
        {
            var tile = muzzleTile + new Vector2i(dirX * i, 0);
            var local = new Vector2(tile.X + 0.5f, tile.Y + 0.5f);

            if (aabb.Contains(local))
            {
                gridBeam.Add(local);
                continue;
            }

            if (++pastEdge > SpaceBeamTiles)
                break;

            spaceBeam.Add(local);
        }

        var beamPath = new List<Vector2>(gridBeam);
        beamPath.AddRange(spaceBeam);
        DisintegrateAlongBeam(grid, cannon, beamPath);

        var gridRot = _xform.GetWorldRotation(grid);
        var offset = new Vector2(0f, comp.BeamOffsetY);

        foreach (var local in gridBeam)
        {
            SpawnBeamPiece(grid, gridComp, local, offset, gridRot);
        }

        foreach (var local in spaceBeam)
        {
            SpawnBeamPiece(grid, gridComp, local, offset, gridRot);
        }
    }

    private void SpawnBeamPiece(EntityUid grid, MapGridComponent gridComp, Vector2 localTileCenter, Vector2 offset, Angle gridRot)
    {
        var tile = new Vector2i((int) MathF.Floor(localTileCenter.X), (int) MathF.Floor(localTileCenter.Y));
        var onFloor = _map.TryGetTileRef(grid, gridComp, tile, out var tileRef) && !tileRef.Tile.IsEmpty;
        var coords = new EntityCoordinates(grid, localTileCenter + offset);

        if (onFloor)
        {
            SpawnAtPosition(BeamProto, coords);
            return;
        }

        var map = _xform.ToMapCoordinates(coords);
        var spaceBeam = Spawn(BeamProto, map);
        _xform.SetWorldRotation(spaceBeam, gridRot);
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

            if (HasComp<MapGridComponent>(ent) || HasComp<MapComponent>(ent) ||
                HasComp<BluespaceArtilleryCannonComponent>(ent) ||
                HasComp<BluespaceArtilleryConsoleComponent>(ent) ||
                HasComp<GhostComponent>(ent) ||
                HasComp<ItemComponent>(ent) ||
                MetaData(ent).EntityPrototype?.ID == HolofanProto)
            {
                continue;
            }

            QueueDel(ent);
        }
    }

    private void RestoreLoad(EntityUid cannon, BluespaceArtilleryCannonComponent comp)
    {
        if (TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) && comp.BaseLoad > 0f)
            receiver.Load = comp.BaseLoad;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var cur = _timing.CurTime;

        var cannons = EntityQueryEnumerator<BluespaceArtilleryCannonComponent>();
        while (cannons.MoveNext(out var cannon, out var comp))
        {
            switch (comp.Phase)
            {
                case BsaStatus.Charging:
                    var powered = TryComp<ApcPowerReceiverComponent>(cannon, out var receiver) && receiver.Powered;

                    if (receiver != null)
                    {
                        var available = (comp.ChargeEnd - comp.ChargeStart - PowerSettleTime).TotalSeconds;
                        var ramp = Math.Min(comp.ChargingLoadRampTime, Math.Max(0, available));
                        var t = ramp <= 0 ? 1f : (float) Math.Clamp((cur - comp.ChargeStart).TotalSeconds / ramp, 0, 1);
                        var load = comp.BaseLoad + (comp.ChargingLoad - comp.BaseLoad) * t;
                        if (MathF.Abs(receiver.Load - load) > 1f)
                            receiver.Load = load;
                    }

                    if (!comp.BeamFired && !_cfg.GetCVar(BluespaceArtilleryCVars.Enabled))
                    {
                        AbortCharge(cannon, comp, "bsa-error-disabled");
                        break;
                    }

                    if (powered)
                    {
                        comp.PowerLostAt = null;
                    }
                    else
                    {
                        comp.PowerLostAt ??= cur;

                        if (!comp.BeamFired && cur - comp.PowerLostAt.Value > PowerGrace)
                        {
                            AbortCharge(cannon, comp, "bsa-fizzle-no-power");
                            break;
                        }
                    }

                    if (!comp.BeamFired && cur >= comp.ChargeEnd && powered)
                    {
                        if (comp.PendingTarget is not { } pending || !_map.MapExists(pending.MapId))
                        {
                            AbortCharge(cannon, comp, "bsa-fizzle-target-lost");
                            break;
                        }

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
            if (console.Cannons.Count == 0)
                continue;

            if (console.Cannons.RemoveAll(c => !IsValidCannon(c)) > 0)
                UpdateUi(uid, console);

            if (cur >= console.NextUiUpdate)
            {
                if (_ui.IsUiOpen(uid, BsaUiKey.Key))
                {
                    var busy = false;
                    foreach (var other in console.Cannons)
                    {
                        if (Comp<BluespaceArtilleryCannonComponent>(other).Phase != BsaStatus.Idle)
                            busy = true;
                    }

                    console.NextUiUpdate = cur + (busy ? UiRefresh : IdleUiRefresh);
                    UpdateUi(uid, console, force: true);
                }
            }
        }
    }

    private void UpdateUi(EntityUid uid, BluespaceArtilleryConsoleComponent console, bool force = false)
    {
        if (!force && !_ui.IsUiOpen(uid, BsaUiKey.Key))
            return;

        var cur = _timing.CurTime;
        var state = new BsaConsoleBoundUserInterfaceState { MaxCannons = console.MaxCannons };

        foreach (var cannon in console.Cannons)
        {
            if (!TryComp<BluespaceArtilleryCannonComponent>(cannon, out var comp) || TerminatingOrDeleted(cannon))
                continue;

            var entry = new BsaCannonEntry
            {
                Cannon = GetNetEntity(cannon),
                Status = comp.Phase,
                CannonTile = CurrentOrigin(cannon, comp),
                OffsetX = comp.OffsetX,
                OffsetY = comp.OffsetY,
                Direction = comp.Direction,
            };

            if (comp.Phase == BsaStatus.Charging)
            {
                var total = (comp.ChargeEnd - comp.ChargeStart).TotalSeconds;
                var elapsed = (cur - comp.ChargeStart).TotalSeconds;
                entry.ChargeProgress = total <= 0 ? 1f : (float) Math.Clamp(elapsed / total, 0, 1);
            }

            if (comp.Phase == BsaStatus.Cooldown)
                entry.CooldownRemaining = (float) Math.Max(0, (comp.CooldownEnd - cur).TotalSeconds);

            state.Cannons.Add(entry);
        }

        AddTargets(state);

        _ui.SetUiState(uid, BsaUiKey.Key, state);
    }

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
