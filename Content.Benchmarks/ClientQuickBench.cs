// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Threading.Tasks;
using Content.Client.Atmos.Components;
using Content.Client._Pirate.AudioMuffle;
using Content.Client._Pirate.Light;
using Content.Client._Pirate.Photo;
using Content.Client._Pirate.ZLevels.Core;
using Content.Client.Sprite;
using Content.Client.StatusIcon;
using Content.IntegrationTests;
using Content.IntegrationTests.Pair;
using Content.Server.Atmos.EntitySystems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Atmos.EntitySystems;
using Content.Shared.Access.Systems;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.IdentityManagement;
using Content.Shared.Inventory;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Maps;
using Content.Shared.Overlays;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Content.Shared._Pirate.Light;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Client.Timing;
using Robust.Shared;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Physics;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;
using ClientPointLightComponent = Robust.Client.GameObjects.PointLightComponent;
using ClientSpriteComponent = Robust.Client.GameObjects.SpriteComponent;
using ServerPointLightComponent = Robust.Server.GameObjects.PointLightComponent;

namespace Content.Benchmarks;

/// <summary>
/// Quick, deterministic, headless-safe client frame profiler. Run with:
/// <c>dotnet run --project Content.Benchmarks/Content.Benchmarks.csproj -c Release -- --quick-client delta</c>
/// </summary>
internal static class ClientQuickBench
{
    private const int Warmup = 40;
    private const int Iters = 160;

    private const float FrameDt = 1f / 60f;
    private const float PredictionDt = 0.05f;
    private const float ResimDt = 1f / 45f;

    private const int TargetMobs = 40;
    private const int TargetCandles = 10;
    private const int TargetLoosePens = 60;
    private const int TargetHandPens = 2;
    private const int TargetViewportLamps = 25;

    private const float ViewportWidthPixels = 1280f;
    private const float ViewportHeightPixels = 720f;
    private const float ViewportWidthMeters = ViewportWidthPixels / EyeManager.PixelsPerMeter;
    private const float ViewportHeightMeters = ViewportHeightPixels / EyeManager.PixelsPerMeter;

    private const double Budget60HzUs = 16667.0;
    private const double Budget144HzUs = 6944.0;

    public static async Task RunAsync(string mapArg)
    {
        var repoRoot = ConfigurePathOffset();
        var mapSetting = string.Equals(mapArg, "delta", StringComparison.OrdinalIgnoreCase) ? "Delta" : mapArg;

        PoolManager.Startup();
        TestPair pair = null;
        try
        {
            pair = await PoolManager.GetServerClient(
                new PoolSettings
                {
                    Dirty = true,
                    Connected = true,
                    DummyTicker = false,
                    Map = mapSetting,
                    TestName = "ClientQuickBench",
                },
                new ExternalTestContext("QuickClient", StreamWriter.Null));

            await ExecuteAsync(pair, mapArg, mapSetting, repoRoot);
            await pair.CleanReturnAsync();
        }
        catch
        {
            if (pair != null)
            {
                try
                {
                    await pair.KillAsync();
                }
                catch
                {
                    // Preserve the original failure.
                }
            }

            throw;
        }
        finally
        {
            PoolManager.Shutdown();
        }
    }

    private static string ConfigurePathOffset()
    {
        var baseDir = new DirectoryInfo(AppContext.BaseDirectory);
        var ups = 0;
        DirectoryInfo root = null;
        for (var dir = baseDir; dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "Resources")) &&
                Directory.Exists(Path.Combine(dir.FullName, "RobustToolbox")))
            {
                root = dir;
                break;
            }

            ups++;
        }

        if (root == null)
            throw new InvalidOperationException($"Could not find repository root above {AppContext.BaseDirectory}");

        var offsetSteps = Math.Max(0, ups - 2);
        ProgramShared.PathOffset = string.Concat(Enumerable.Repeat("../", offsetSteps));
        return root.FullName;
    }

    private static async Task ExecuteAsync(TestPair pair, string mapArg, string mapSetting, string repoRoot)
    {
        var server = pair.Server;
        var client = pair.Client;
        var report = new SetupReport
        {
            MapArg = mapArg,
            MapSetting = mapSetting,
        };

        Console.WriteLine("=== Goob-Station client quick benchmark (ClientQuickBench) ===");
        Console.WriteLine($"Loading map argument '{mapArg}' as GameMapPrototype '{mapSetting}'...");

        if (!server.ProtoMan.TryIndex<GameMapPrototype>(mapSetting, out var mapProto) || mapProto == null)
            throw new InvalidOperationException($"Unknown GameMapPrototype '{mapSetting}'");

        report.MapPrototypeId = mapProto.ID;
        report.MapPath = mapProto.MapPath.ToString();
        report.ResourcesPath = Path.Combine(repoRoot, "Resources", report.MapPath.TrimStart('/'));

        EntityUid serverPlayer = default;
        EntityUid clientPlayer = default;
        for (var attempt = 0; attempt < 120; attempt++)
        {
            if (pair.Player?.AttachedEntity is { } sp && pair.Client.AttachedEntity is { } cp)
            {
                serverPlayer = sp;
                clientPlayer = cp;
                break;
            }

            await pair.RunTicksSync(1);
        }

        if (!serverPlayer.IsValid() || !clientPlayer.IsValid())
            throw new InvalidOperationException("Client/server player did not attach in time");

        report.ServerPlayerUid = serverPlayer.Id;
        report.ClientPlayerUid = clientPlayer.Id;

        // Pin Delta's map transform and arrival tile to the Phase 0 baseline scene so counters/parity stay reproducible.
        if (string.Equals(mapSetting, "Delta", StringComparison.OrdinalIgnoreCase))
        {
            var mapSys = server.EntMan.System<SharedMapSystem>();
            var xforms = server.EntMan.System<SharedTransformSystem>();
            var playerXform = server.EntMan.GetComponent<TransformComponent>(serverPlayer);
            var mapId = playerXform.MapID;
            var gridUid = playerXform.GridUid;
            if (gridUid != null && server.EntMan.TryGetComponent<MapGridComponent>(gridUid.Value, out var grid))
            {
                var pinnedPos = new Vector2(488.9249f, -601.6937f);
                var pinnedGridRot = new Angle(0.453);
                var tileLocal = mapSys.TileCenterToVector(gridUid.Value, grid, new Vector2i(-10, 91));
                var gridPos = pinnedPos - pinnedGridRot.RotateVec(tileLocal);
                await server.WaitAssertion(() =>
                {
                    xforms.SetWorldPositionRotation(gridUid.Value, gridPos, pinnedGridRot);
                    xforms.SetMapCoordinates(serverPlayer, new MapCoordinates(pinnedPos, mapId));
                });
                await pair.RunTicksSync(3);
            }
        }

        await client.WaitAssertion(() => client.ResolveDependency<IRobustRandom>().SetSeed(42));
        await server.WaitAssertion(() => SetupServerScene(pair, serverPlayer, report));

        // 40 synced warmup ticks so PVS, appearance, fire visuals, potted icons and audio muffle graph settle.
        await pair.RunTicksSync(40);

        await client.WaitAssertion(() =>
        {
            PinClientEyeOffset(client.ResolveDependency<IEyeManager>());
            CollectClientDiagnostics(pair, report);
        });

        report.ServerEntityCount = server.EntMan.EntityCount;
        report.ClientEntityCount = client.EntMan.EntityCount;
        PrintSetupReport(report);

        var results = new BenchResults();
        await client.WaitAssertion(() => RunClientMeasurements(pair, results));
        PrintResults(results, report);
    }

    private static void SetupServerScene(TestPair pair, EntityUid player, SetupReport report)
    {
        var server = pair.Server;
        var entMan = server.EntMan;
        var xforms = entMan.System<SharedTransformSystem>();
        var mapSys = entMan.System<SharedMapSystem>();
        var tileMan = server.ResolveDependency<ITileDefinitionManager>();
        var rand = server.ResolveDependency<IRobustRandom>();
        var inventory = entMan.System<InventorySystem>();
        var handsSys = entMan.System<SharedHandsSystem>();
        var flammableSys = entMan.System<FlammableSystem>();

        rand.SetSeed(42);

        entMan.EnsureComponent<ShowJobIconsComponent>(player);
        entMan.EnsureComponent<ShowHealthIconsComponent>(player);

        // Ensure the local player has exactly two usable hand slots.
        var hands = entMan.EnsureComponent<HandsComponent>(player);
        report.PlayerHandsBefore = hands.Count;
        if (hands.Count < 2)
        {
            var attempts = 0;
            while (hands.Count < 2 && attempts < 4)
            {
                var handName = $"bench_hand_{hands.Count}";
                var currentHands = hands.Hands;
                if (!currentHands.ContainsKey(handName))
                {
                    var location = hands.Count == 0 ? HandLocation.Left : HandLocation.Right;
                    handsSys.AddHand((player, hands), handName, location);
                }

                attempts++;
            }
        }

        report.PlayerHandsAfter = hands.Count;
        if (hands.Count < 2 || hands.SortedHands.Count < 2)
            throw new InvalidOperationException($"Local player only has {hands.Count} hands after setup");

        var sortedHands = new List<string>(hands.SortedHands);
        report.PlayerHands = string.Join(", ", sortedHands);
        handsSys.SetActiveHand((player, hands), sortedHands[0]);

        if (inventory.TryGetSlotEntity(player, "id", out _) ||
            inventory.SpawnItemInSlot(player, "id", "PassengerIDCard", silent: true, force: true))
        {
            report.PlayerIdCard = true;
        }

        var playerCoords = xforms.GetMapCoordinates(player);
        var mapId = playerCoords.MapId;
        var playerPos = playerCoords.Position;
        report.ServerPlayerPosition = FormattableString.Invariant($"{playerPos} map={mapId}");

        // Grid with the most children on the player's map.
        EntityUid gridUid = default;
        MapGridComponent grid = null;
        TransformComponent gridXform = null;
        var gridCandidates = 0;
        var gridQuery = entMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
        while (gridQuery.MoveNext(out var guid, out var gcomp, out var gxform))
        {
            if (gxform.MapID != mapId)
                continue;

            gridCandidates++;
            if (grid == null ||
                gxform.ChildCount > gridXform.ChildCount ||
                (gxform.ChildCount == gridXform.ChildCount && guid.Id < gridUid.Id))
            {
                gridUid = guid;
                grid = gcomp;
                gridXform = gxform;
            }
        }

        if (grid == null)
        {
            var fallbackQuery = entMan.AllEntityQueryEnumerator<MapGridComponent, TransformComponent>();
            while (fallbackQuery.MoveNext(out var guid, out var gcomp, out var gxform))
            {
                if (grid == null ||
                    gxform.ChildCount > gridXform.ChildCount ||
                    (gxform.ChildCount == gridXform.ChildCount && guid.Id < gridUid.Id))
                {
                    gridUid = guid;
                    grid = gcomp;
                    gridXform = gxform;
                }
            }
        }

        if (grid == null)
            throw new InvalidOperationException("No MapGridComponent found on any map");

        report.GridCandidates = gridCandidates;
        report.GridUid = gridUid.Id;
        report.GridChildren = gridXform.ChildCount;

        // Enumerate grid tiles once and retain floor tiles matching the content filter.
        var floorTiles = new List<Vector2i>();
        var totalTiles = 0;
        foreach (var tileRef in mapSys.GetAllTiles(gridUid, grid))
        {
            totalTiles++;
            if (!tileMan.TryGetDefinition(tileRef.Tile.TypeId, out var tileDef) ||
                tileDef is not ContentTileDefinition contentTile)
            {
                continue;
            }

            if (contentTile.IsSubFloor ||
                contentTile.ID == ContentTileDefinition.SpaceID ||
                (!contentTile.ID.Contains("Floor") && !contentTile.ID.Contains("Plating")))
            {
                continue;
            }

            floorTiles.Add(tileRef.GridIndices);
        }

        report.TotalGridTiles = totalTiles;
        report.FloorTiles = floorTiles.Count;

        var floorSet = new HashSet<Vector2i>(floorTiles);
        var tileEntityCounts = new Dictionary<Vector2i, int>();
        var xformQuery = entMan.GetEntityQuery<TransformComponent>();
        var xformEnum = entMan.AllEntityQueryEnumerator<TransformComponent>();
        while (xformEnum.MoveNext(out _, out var xform))
        {
            if (xform.MapID != mapId)
                continue;

            var worldPos = xforms.GetWorldPosition(xform, xformQuery);
            var indices = mapSys.TileIndicesFor(gridUid, grid, new MapCoordinates(worldPos, mapId));
            if (!floorSet.Contains(indices))
                continue;

            tileEntityCounts.TryGetValue(indices, out var count);
            tileEntityCounts[indices] = count + 1;
        }

        var viewSize = new Vector2(ViewportWidthMeters, ViewportHeightMeters);
        var viewportBox = Box2.CenteredAround(playerPos, viewSize);
        var playerTile = mapSys.TileIndicesFor(gridUid, grid, playerCoords);

        // Pick the populated floor tile inside the local viewport with deterministic tie-breaks.
        Vector2i? centerTile = null;
        var centerWorld = Vector2.Zero;
        var centerCount = -1;
        var centerDistSq = float.MaxValue;
        var viewportFloorTiles = 0;
        foreach (var tile in floorTiles)
        {
            var world = mapSys.GridTileToWorldPos(gridUid, grid, tile);
            if (!viewportBox.Contains(world))
                continue;

            viewportFloorTiles++;
            tileEntityCounts.TryGetValue(tile, out var count);
            var distSq = (world - playerPos).LengthSquared();
            if (centerTile == null ||
                count > centerCount ||
                (count == centerCount &&
                 (distSq < centerDistSq ||
                  (distSq == centerDistSq &&
                   (tile.X < centerTile.Value.X ||
                    (tile.X == centerTile.Value.X && tile.Y < centerTile.Value.Y))))))
            {
                centerTile = tile;
                centerWorld = world;
                centerCount = count;
                centerDistSq = distSq;
            }
        }

        if (centerTile == null)
        {
            // Fallback should never happen on Delta, but keeps the profiler deterministic on odd maps.
            foreach (var tile in floorTiles)
            {
                var world = mapSys.GridTileToWorldPos(gridUid, grid, tile);
                var distSq = (world - playerPos).LengthSquared();
                if (centerTile != null && distSq >= centerDistSq)
                    continue;

                centerTile = tile;
                centerWorld = world;
                centerDistSq = distSq;
                tileEntityCounts.TryGetValue(tile, out centerCount);
            }
        }

        if (centerTile == null)
            throw new InvalidOperationException("No floor tiles matched the filter on the selected grid");

        report.ViewportFloorTiles = viewportFloorTiles;
        report.SpawnCenterTile = FormattableString.Invariant($"{centerTile.Value.X},{centerTile.Value.Y}");
        report.SpawnCenterEntities = Math.Max(0, centerCount);

        // Count existing viewport lamps before adding replacements.
        var existingLamps = 0;
        var lampQuery = entMan.EntityQueryEnumerator<LampGlowComponent, ServerPointLightComponent, TransformComponent>();
        while (lampQuery.MoveNext(out _, out _, out _, out var lampXform))
        {
            if (lampXform.MapID != mapId)
                continue;

            var pos = xforms.GetWorldPosition(lampXform, xformQuery);
            if (viewportBox.Contains(pos))
                existingLamps++;
        }

        var missingLamps = Math.Max(0, TargetViewportLamps - existingLamps);
        report.ExistingViewportLamps = existingLamps;
        report.MissingLamps = missingLamps;

        var requiredTiles = TargetMobs + TargetCandles + TargetLoosePens + TargetHandPens + missingLamps;
        var chosenTiles = new List<Vector2i>(requiredTiles);
        var chosenSet = new HashSet<Vector2i>();
        var insideCandidates = new List<(Vector2i Tile, Vector2 World)>();
        foreach (var tile in floorTiles)
        {
            if (tile == playerTile)
                continue;

            var world = mapSys.GridTileToWorldPos(gridUid, grid, tile);
            if (viewportBox.Contains(world))
                insideCandidates.Add((tile, world));
        }

        if (insideCandidates.Count == 0)
            throw new InvalidOperationException($"No floor tiles found inside the local player viewport (playerPos={playerPos}, map={mapId}, floorTiles={floorTiles.Count}, playerTile={playerTile})");

        insideCandidates.Sort((a, b) =>
        {
            var da = (a.World - centerWorld).LengthSquared();
            var db = (b.World - centerWorld).LengthSquared();
            var cmp = da.CompareTo(db);
            if (cmp != 0)
                return cmp;
            cmp = a.Tile.X.CompareTo(b.Tile.X);
            return cmp != 0 ? cmp : a.Tile.Y.CompareTo(b.Tile.Y);
        });

        foreach (var candidate in insideCandidates)
        {
            if (chosenTiles.Count >= requiredTiles)
                break;

            if (chosenSet.Add(candidate.Tile))
                chosenTiles.Add(candidate.Tile);
        }

        // Reuse viewport tiles instead of placing spawns outside the local viewport when it has fewer floor tiles than spawns.
        for (var i = 0; chosenTiles.Count < requiredTiles; i++)
            chosenTiles.Add(insideCandidates[i % insideCandidates.Count].Tile);

        // FlammableSystem extinguishes fires on oxygenless tiles, so keep burning candles in breathable air.
        var atmosphere = entMan.System<AtmosphereSystem>();
        bool HasOxygen(Vector2i tile)
        {
            var air = atmosphere.GetTileMixture(gridUid, null, tile, false);
            return air != null && air.GetMoles(Gas.Oxygen) >= 1f;
        }

        for (var slot = TargetMobs; slot < TargetMobs + TargetCandles; slot++)
        {
            var current = chosenTiles[slot];
            if (HasOxygen(current))
                continue;

            Vector2i? replacement = null;
            foreach (var candidate in insideCandidates)
            {
                if (candidate.Tile == playerTile || chosenSet.Contains(candidate.Tile) || !HasOxygen(candidate.Tile))
                    continue;

                replacement = candidate.Tile;
                break;
            }

            if (replacement == null)
            {
                foreach (var candidate in insideCandidates)
                {
                    if (!HasOxygen(candidate.Tile))
                        continue;

                    replacement = candidate.Tile;
                    break;
                }
            }

            if (replacement == null)
            {
                for (var i = 0; i < floorTiles.Count; i++)
                {
                    var tile = floorTiles[i];
                    if (tile == playerTile || !HasOxygen(tile))
                        continue;

                    replacement = tile;
                    break;
                }
            }

            if (replacement == null)
                throw new InvalidOperationException($"No breathable tile available for burning candle at {current}");

            chosenSet.Remove(current);
            chosenTiles[slot] = replacement.Value;
            chosenSet.Add(replacement.Value);
        }

        // Keep all missing lamps on the closest viewport tiles so the viewport reaches the target lamp count.
        var lampSlotStart = TargetMobs + TargetCandles + TargetLoosePens + TargetHandPens;
        for (var i = 0; i < missingLamps; i++)
            chosenTiles[lampSlotStart + i] = insideCandidates[i % insideCandidates.Count].Tile;

        report.SelectedSpawnTiles = chosenTiles.Count;
        var spawnTiles = chosenTiles.Take(requiredTiles).ToArray();
        var cursor = 0;

        // 40 MobHuman with ID cards.
        var mobIdCards = 0;
        for (var i = 0; i < TargetMobs; i++)
        {
            var coords = mapSys.GridTileToLocal(gridUid, grid, spawnTiles[cursor++]);
            var mob = entMan.SpawnAtPosition("MobHuman", coords);
            if (inventory.SpawnItemInSlot(mob, "id", "PassengerIDCard", silent: true, force: true))
                mobIdCards++;
        }

        report.SpawnedMobs = TargetMobs;
        report.MobIdCards = mobIdCards;
        if (mobIdCards != TargetMobs)
            throw new InvalidOperationException($"Only {mobIdCards}/{TargetMobs} spawned mobs received an ID card");

        // 10 burning candles (Flammable + FireVisuals).
        var ignitedCandles = 0;
        for (var i = 0; i < TargetCandles; i++)
        {
            var coords = mapSys.GridTileToLocal(gridUid, grid, spawnTiles[cursor++]);
            var candle = entMan.SpawnAtPosition("Candle", coords);
            if (!entMan.TryGetComponent<FlammableComponent>(candle, out var flammable))
                throw new InvalidOperationException("Spawned Candle has no FlammableComponent");

            flammableSys.Ignite(candle, null, flammable);
            if (flammable.OnFire)
                ignitedCandles++;
        }

        report.SpawnedCandles = TargetCandles;
        report.IgnitedCandles = ignitedCandles;
        if (ignitedCandles != TargetCandles)
            throw new InvalidOperationException($"Only {ignitedCandles}/{TargetCandles} candles ignited");

        // 60 loose pens.
        for (var i = 0; i < TargetLoosePens; i++)
        {
            var coords = mapSys.GridTileToLocal(gridUid, grid, spawnTiles[cursor++]);
            entMan.SpawnAtPosition("Pen", coords);
        }

        report.SpawnedLoosePens = TargetLoosePens;

        // 2 pens picked up into the local player's two hands so ItemStatusPanel/Identity.Name has items to resolve.
        var handPens = 0;
        for (var i = 0; i < TargetHandPens; i++)
        {
            var coords = mapSys.GridTileToLocal(gridUid, grid, spawnTiles[cursor++]);
            var pen = entMan.SpawnAtPosition("Pen", coords);
            var handId = sortedHands[i % sortedHands.Count];
            if (!handsSys.TryPickup(player, pen, handId, checkActionBlocker: false, animateUser: false, animate: false, handsComp: hands))
                throw new InvalidOperationException($"Failed to pick up hand pen into hand '{handId}'");

            handPens++;
        }

        report.HandPensPicked = handPens;

        // Add missing always-on viewport lamps.
        var addedLamps = 0;
        for (var i = 0; i < missingLamps; i++)
        {
            var coords = mapSys.GridTileToLocal(gridUid, grid, spawnTiles[cursor++]);
            entMan.SpawnAtPosition("AlwaysPoweredWallLight", coords);
            addedLamps++;
        }

        report.AddedLamps = addedLamps;
        if (cursor != requiredTiles)
            throw new InvalidOperationException($"Spawn cursor mismatch {cursor}/{requiredTiles}");
    }

    private static void CollectClientDiagnostics(TestPair pair, SetupReport report)
    {
        var client = pair.Client;
        var entMan = client.EntMan;
        var local = client.AttachedEntity ??
                    throw new InvalidOperationException("Client local player is not attached");

        report.ClientPlayerUid = local.Id;
        entMan.EnsureComponent<ShowJobIconsComponent>(local);
        entMan.EnsureComponent<ShowHealthIconsComponent>(local);

        var xforms = entMan.System<SharedTransformSystem>();
        var playerCoords = xforms.GetMapCoordinates(local);
        report.ClientPlayerPosition = FormattableString.Invariant($"{playerCoords.Position} map={playerCoords.MapId}");

        var eyeMan = client.ResolveDependency<IEyeManager>();
        var eye = eyeMan.CurrentEye;
        report.ClientEyePosition = FormattableString.Invariant(
            $"{eye.Position.Position} map={eye.Position.MapId} rot={eye.Rotation.Theta:F3} zoom={eye.Zoom} offset={eye.Offset}");
        report.ClientEyeZoom = eye.Zoom.X;

        var mapId = eye.Position.MapId;
        var viewCenter = eye.Position.Position + eye.Offset;
        if (mapId == MapId.Nullspace)
        {
            mapId = playerCoords.MapId;
            viewCenter = playerCoords.Position;
        }

        var viewportBox = Box2.CenteredAround(viewCenter, new Vector2(ViewportWidthMeters, ViewportHeightMeters) * eye.Zoom);

        var statusSys = entMan.System<StatusIconSystem>();
        var statusQuery = entMan.EntityQueryEnumerator<StatusIconComponent, ClientSpriteComponent, TransformComponent, MetaDataComponent>();
        var statusScanned = 0;
        var statusWithIcons = 0;
        var statusIconsTotal = 0;
        while (statusQuery.MoveNext(out var uid, out _, out var sprite, out var xform, out var meta))
        {
            if (xform.MapID != mapId || !sprite.Visible)
                continue;

            statusScanned++;
            var icons = statusSys.GetStatusIcons(uid, meta);
            if (icons.Count > 0)
            {
                statusWithIcons++;
                statusIconsTotal += icons.Count;
            }
        }

        report.ClientStatusScanned = statusScanned;
        report.ClientStatusWithIcons = statusWithIcons;
        report.ClientStatusIconsTotal = statusIconsTotal;

        var lampsInViewport = 0;
        var lampQuery = entMan.EntityQueryEnumerator<LampGlowComponent, ClientPointLightComponent, TransformComponent>();
        while (lampQuery.MoveNext(out _, out _, out _, out var lampXform))
        {
            if (lampXform.MapID != mapId)
                continue;

            var pos = xforms.GetWorldPosition(lampXform);
            if (viewportBox.Contains(pos))
                lampsInViewport++;
        }

        report.ClientLampsInViewport = lampsInViewport;

        var gasChunks = 0;
        var gasQuery = entMan.EntityQueryEnumerator<GasTileOverlayComponent>();
        while (gasQuery.MoveNext(out _, out var gasOverlay))
            gasChunks += gasOverlay.Chunks.Count;

        report.ClientGasChunks = gasChunks;

        var fireVisuals = 0;
        var burningWithLight = 0;
        var burningWithValidLight = 0;
        var fireQuery = entMan.EntityQueryEnumerator<FireVisualsComponent, TransformComponent>();
        while (fireQuery.MoveNext(out _, out var fire, out _))
        {
            fireVisuals++;
            if (fire.LightEntity is { } light && entMan.EntityExists(light))
            {
                burningWithLight++;
                if (entMan.HasComponent<ClientPointLightComponent>(light))
                    burningWithValidLight++;
            }
        }

        report.ClientFireVisuals = fireVisuals;
        report.ClientBurningVisuals = burningWithLight;
        report.ClientBurningWithLight = burningWithValidLight;

        if (entMan.TryGetComponent<HandsComponent>(local, out var hands))
        {
            report.ClientHands = hands.SortedHands.Count;
            var handsSys = entMan.System<SharedHandsSystem>();
            var held = 0;
            foreach (var handId in hands.SortedHands)
            {
                if (handsSys.TryGetHeldItem((local, hands), handId, out _))
                    held++;
            }

            report.ClientHeldItems = held;
        }

        var muffle = entMan.System<AudioMuffleSystem>();
        report.ClientMuffleTiles = muffle.TileDataDict.Count;
        report.ClientMuffleBlockerTiles = muffle.ReverseBlockerIndicesDict.Count;
        var blockers = 0;
        foreach (var entry in muffle.ReverseBlockerIndicesDict)
            blockers += entry.Value.Count;

        report.ClientMuffleBlockers = blockers;
        report.ClientMuffleHasPlayer = muffle.ResolvePlayer() != null;
        report.ClientMuffleHasGrid = muffle.ResolvePlayerGrid(playerCoords) != null;
    }

    private static void RunClientMeasurements(TestPair pair, BenchResults results)
    {
        var client = pair.Client;
        var entMan = client.EntMan;
        var sysMan = entMan.EntitySysManager;

        var timing = client.Timing;
        var clientTiming = (IClientGameTiming) timing;
        var originalTick = timing.CurTick;

        // Scenario 1: full FrameUpdate and per-system FrameUpdate at honest 144 Hz / 20 Hz tick cadence.
        try
        {
            results.FrameUpdateFull = MeasureDriven(Warmup, Iters, timing, originalTick, 7,
                () => sysMan.FrameUpdate(FrameDt));
            var frameSystems = ReadSystemOrder(sysMan, "_frameUpdateOrder");
            results.FrameUpdateSystemCount = frameSystems.Length;
            foreach (var system in frameSystems)
            {
                var sys = system;
                var sample = MeasureDriven(Warmup, Iters, timing, originalTick, 7,
                    () => sys.FrameUpdate(FrameDt));
                results.FrameSystems.Add(new SystemMetric(sys.GetType().Name, sample));
            }

            foreach (var system in frameSystems)
            {
                if (system is not SpriteFadeSystem spriteFade)
                    continue;

                results.SpriteFadeTickRefresh = MeasureDriven(Warmup, Iters, timing, originalTick, 1,
                    () => spriteFade.FrameUpdate(FrameDt));
                break;
            }
        }
        finally
        {
            timing.CurTick = originalTick;
        }

        // Scenario 3 runs before Scenario 2 so scene mutation by Update workloads does not affect mirrors.
        RunMirroredPasses(pair, results);

        // Scenario 2: per-system Update for normal prediction and 4-tick resimulation.
        var updateSystems = ReadSystemOrder(sysMan, "_updateOrder");
        results.UpdateSystemCount = updateSystems.Length;
        var baseTick = timing.CurTick;
        var normalTick = new GameTick(baseTick.Value + 1);
        var resimTick = new GameTick(baseTick.Value + 4);
        var timingSnapshot = new TimingSnapshot(timing, clientTiming);

        try
        {
            // Normal: 1 predicted tick, IsFirstTimePredicted=true, dt=0.05.
            if (!timing.IsFirstTimePredicted)
                clientTiming.EndPastPrediction();

            timing.InSimulation = true;
            timing.CurTick = normalTick;
            clientTiming.LastRealTick = baseTick;
            clientTiming.LastProcessedTick = normalTick;

            foreach (var updateSystem in updateSystems)
            {
                if (!timing.IsFirstTimePredicted)
                    clientTiming.EndPastPrediction();

                timing.InSimulation = true;
                timing.CurTick = normalTick;
                clientTiming.LastRealTick = baseTick;
                clientTiming.LastProcessedTick = normalTick;

                var sys = updateSystem;
                var normal = Measure(Warmup, Iters, () => sys.Update(PredictionDt));
                results.UpdateSystems.Add(new UpdateSystemMetric(sys.GetType().Name, normal, default));
            }

            // Resimulation: IsFirstTimePredicted=false for a 4-tick burst, dt=1/45.
            if (timing.IsFirstTimePredicted)
                clientTiming.StartPastPrediction();

            timing.InSimulation = true;
            timing.CurTick = resimTick;
            clientTiming.LastRealTick = baseTick;
            clientTiming.LastProcessedTick = resimTick;

            for (var i = 0; i < results.UpdateSystems.Count; i++)
            {
                if (timing.IsFirstTimePredicted)
                    clientTiming.StartPastPrediction();

                timing.InSimulation = true;
                timing.CurTick = resimTick;
                clientTiming.LastRealTick = baseTick;
                clientTiming.LastProcessedTick = resimTick;

                var sys = updateSystems[i];
                var resim = Measure(Warmup, Iters, () =>
                {
                    sys.Update(ResimDt);
                    sys.Update(ResimDt);
                    sys.Update(ResimDt);
                    sys.Update(ResimDt);
                });

                var current = results.UpdateSystems[i];
                results.UpdateSystems[i] = new UpdateSystemMetric(current.Name, current.Normal, resim);
            }
        }
        finally
        {
            timingSnapshot.Restore(timing, clientTiming);
        }
    }

    private static void RunMirroredPasses(TestPair pair, BenchResults results)
    {
        var player = pair.Client.AttachedEntity ??
                     throw new InvalidOperationException("Client local player is not attached");
        var passes = new MirroredOverlayPasses(pair, player);
        var timing = pair.Client.Timing;
        var originalTick = timing.CurTick;
        var eyeMan = pair.Client.ResolveDependency<IEyeManager>();
        var originalEyeOffset = eyeMan.CurrentEye.Offset;
        PinClientEyeOffset(eyeMan);
        var (mapId, worldAabb, worldBounds, eye) = passes.GetViewport();
        var heatArea = worldAabb.Enlarged(1.4f);
        CollectGarbage();

        try
        {
            const string statusName = "StatusIconOverlay.PrepareIconsForBenchmark";
            const string lampName = "LampGlowOverlay.PrepareVisibleLampsForBenchmark";
            const string heatName = "HeatHazeOverlay.CollectHeatSpotsForBenchmark";
            var statusIcons = 0;
            var lampCount = 0;
            var heatSpots = 0;

            var statusSteady = MeasureDriven(Warmup, Iters, timing, originalTick, 7, () =>
                statusIcons = passes.PrepareStatusIconsForBenchmark(mapId, worldAabb, eye));
            results.StatusIconEntities = passes.LastStatusIconEntities;
            results.StatusIconIcons = statusIcons;
            results.MirrorPasses.Add(new MirrorPassMetric(statusName, "[PRODUCTION 144Hz]", statusSteady, true));

            var statusWorst = MeasureDriven(Warmup, Iters, timing, originalTick, 1, () =>
                statusIcons = passes.PrepareStatusIconsForBenchmark(mapId, worldAabb, eye));
            results.MirrorPasses.Add(new MirrorPassMetric(statusName, "[PRODUCTION 100%TICK]", statusWorst, false));

            var lampSteady = MeasureDriven(Warmup, Iters, timing, originalTick, 7, () =>
                lampCount = passes.PrepareVisibleLampsForBenchmark(mapId, worldAabb, eye, false));
            results.LampGlowLamps = lampCount;
            results.MirrorPasses.Add(new MirrorPassMetric(lampName, "[PRODUCTION 144Hz]", lampSteady, true));

            var lampWorst = MeasureDriven(Warmup, Iters, timing, originalTick, 1, () =>
                lampCount = passes.PrepareVisibleLampsForBenchmark(mapId, worldAabb, eye, true));
            results.MirrorPasses.Add(new MirrorPassMetric(lampName, "[PRODUCTION 100%TICK]", lampWorst, false));

            var heatSteady = MeasureDriven(Warmup, Iters, timing, originalTick, 7, () =>
                heatSpots = passes.CollectHeatSpotsForBenchmark(mapId, worldBounds, heatArea, false));
            results.HeatHazeSpots = heatSpots;
            results.MirrorPasses.Add(new MirrorPassMetric(heatName, "[PRODUCTION 144Hz]", heatSteady, true));

            var heatWorst = MeasureDriven(Warmup, Iters, timing, originalTick, 1, () =>
                heatSpots = passes.CollectHeatSpotsForBenchmark(mapId, worldBounds, heatArea, true));
            results.MirrorPasses.Add(new MirrorPassMetric(heatName, "[PRODUCTION 100%TICK]", heatWorst, false));

            CollectGarbage();
            var itemStatus = Measure(Warmup, Iters, passes.RunItemStatusPass);
            results.MirrorPasses.Add(new MirrorPassMetric("ItemStatusPanel Identity.Name (2 hands)", "[MIRRORED]", itemStatus, true));

            CollectGarbage();
            var audioMuffle = Measure(Warmup, Iters, passes.RunAudioMufflePass);
            results.MirrorPasses.Add(new MirrorPassMetric("AudioMuffleOverlay debug tooltip/scan (blocker lookup)", "[DEBUG OVERLAY]", audioMuffle, false));

            MirroredOverlayPasses.RecordProductionSink(statusIcons + lampCount + heatSpots);
            results.MirrorSink = MirroredOverlayPasses.SinkChecksum;
        }
        finally
        {
            timing.CurTick = originalTick;
            eyeMan.CurrentEye.Offset = originalEyeOffset;
            passes.Dispose();
        }
    }

    private static void PinClientEyeOffset(IEyeManager eyeMan)
    {
        eyeMan.CurrentEye.Offset = new Vector2(0.87918043f, 0.45155245f);
    }

    private static Sample MeasureDriven(int warmup, int iters, IGameTiming timing, GameTick baseTick, int framesPerTick, Action action)
    {
        CollectGarbage();
        var frame = 0;
        for (var i = 0; i < warmup; i++)
        {
            timing.CurTick = new GameTick((uint) (baseTick.Value + (uint) (frame / framesPerTick)));
            action();
            frame++;
        }

        var times = new double[iters];
        long allocSum = 0;
        var frequency = System.Diagnostics.Stopwatch.Frequency;

        for (var i = 0; i < iters; i++)
        {
            timing.CurTick = new GameTick((uint) (baseTick.Value + (uint) (frame / framesPerTick)));
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            action();
            var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            var allocAfter = GC.GetAllocatedBytesForCurrentThread();

            times[i] = (t1 - t0) * 1_000_000.0 / frequency;
            allocSum += allocAfter - allocBefore;
            frame++;
        }

        return Sample.From(times, allocSum / (double) iters);
    }

    private static IEntitySystem[] ReadSystemOrder(IEntitySystemManager systemManager, string fieldName)
    {
        var manager = (EntitySystemManager) systemManager;
        var orderedTypes = fieldName switch
        {
            "_frameUpdateOrder" => manager.FrameUpdateOrder,
            "_updateOrder" => manager.TickUpdateOrder,
            _ => throw new ArgumentOutOfRangeException(nameof(fieldName), fieldName, "Unknown system order")
        };

        return orderedTypes.Select(type => (IEntitySystem) systemManager.GetEntitySystem(type)).ToArray();
    }

    private static void CollectGarbage()
    {
        GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: false);
        GC.Collect(0, GCCollectionMode.Forced, blocking: true, compacting: false);
    }

    private static Sample Measure(int warmup, int iters, Action action)
    {
        for (var i = 0; i < warmup; i++)
            action();

        var times = new double[iters];
        long allocSum = 0;
        var frequency = System.Diagnostics.Stopwatch.Frequency;

        for (var i = 0; i < iters; i++)
        {
            var allocBefore = GC.GetAllocatedBytesForCurrentThread();
            var t0 = System.Diagnostics.Stopwatch.GetTimestamp();
            action();
            var t1 = System.Diagnostics.Stopwatch.GetTimestamp();
            var allocAfter = GC.GetAllocatedBytesForCurrentThread();

            times[i] = (t1 - t0) * 1_000_000.0 / frequency;
            allocSum += allocAfter - allocBefore;
        }

        return Sample.From(times, allocSum / (double) iters);
    }

    private static void PrintSetupReport(SetupReport r)
    {
        Console.WriteLine();
        Console.WriteLine("--- Setup ---");
        Console.WriteLine($"Map: GameMapPrototype ID={r.MapPrototypeId}, MapPath={r.MapPath}");
        Console.WriteLine($"Resources map path: {r.ResourcesPath}");
        Console.WriteLine($"Map argument: '{r.MapArg}' -> cvar PoolSettings.Map='{r.MapSetting}'");
        Console.WriteLine($"Totals after spawn+warmup: server entities={r.ServerEntityCount}, client entities={r.ClientEntityCount}");
        Console.WriteLine($"Server player uid={r.ServerPlayerUid}, pos={r.ServerPlayerPosition}");
        Console.WriteLine($"Client player uid={r.ClientPlayerUid}, pos={r.ClientPlayerPosition}");
        Console.WriteLine($"Client eye: {r.ClientEyePosition}");
        Console.WriteLine(FormattableString.Invariant(
            $"Viewport: 1280x720 px / {EyeManager.PixelsPerMeter} px/m = {ViewportWidthMeters:F1} x {ViewportHeightMeters:F1} m around local player (eye zoom={r.ClientEyeZoom:F3})"));
        Console.WriteLine($"Grid: uid={r.GridUid} (map candidates={r.GridCandidates}, TransformComponent children={r.GridChildren})");
        Console.WriteLine($"Tiles: total={r.TotalGridTiles}, floor-filtered={r.FloorTiles}, floor-in-viewport={r.ViewportFloorTiles}; spawn center={r.SpawnCenterTile} (entities-on-tile={r.SpawnCenterEntities}); selected spawn slots={r.SelectedSpawnTiles}");
        Console.WriteLine($"Spawned: mobs={r.SpawnedMobs} (ID cards={r.MobIdCards}), candles={r.SpawnedCandles} (ignited={r.IgnitedCandles}), loose pens={r.SpawnedLoosePens}, hand pens={r.HandPensPicked}; player hands={r.PlayerHandsBefore}->{r.PlayerHandsAfter} [{r.PlayerHands}], player ID card={r.PlayerIdCard}");
        Console.WriteLine($"Viewport lamps: existing={r.ExistingViewportLamps}, target={TargetViewportLamps}, added={r.AddedLamps}, total={r.ExistingViewportLamps + r.AddedLamps}");
        Console.WriteLine($"Client scene checks: status scanned={r.ClientStatusScanned}, with-icons={r.ClientStatusWithIcons}, icons-total={r.ClientStatusIconsTotal}; lamps-in-viewport={r.ClientLampsInViewport}; gas-chunks={r.ClientGasChunks}; FireVisuals comps={r.ClientFireVisuals}, burning-with-light={r.ClientBurningVisuals}, burning-with-pointlight={r.ClientBurningWithLight}; hands={r.ClientHands}, held-items={r.ClientHeldItems}; AudioMuffle tiles={r.ClientMuffleTiles}, blocker-tiles={r.ClientMuffleBlockerTiles}, blockers={r.ClientMuffleBlockers}, has-player={r.ClientMuffleHasPlayer}, has-grid={r.ClientMuffleHasGrid}");
    }

    private static void PrintResults(BenchResults results, SetupReport report)
    {
        PrintScenario1(results);
        PrintScenario2(results);
        PrintScenario3(results, report);
        PrintScenario4(results, report);
    }

    private static void PrintScenario1(BenchResults results)
    {
        const int nameWidth = 52;
        Console.WriteLine();
        Console.WriteLine("=== Scenario 1: client FrameUpdate (dt = 1/60 s, 144 Hz/20 Hz tick cadence), 40 warmup + 160 measured ===");
        Console.WriteLine($"Active client systems in EntitySystemManager._frameUpdateOrder: {results.FrameUpdateSystemCount}");
        Console.WriteLine($"{PadRight("System", nameWidth)} {PadLeft("mean us", 11)} {PadLeft("p50 us", 11)} {PadLeft("p95 us", 11)} {PadLeft("p99 us", 11)} {PadLeft("max us", 11)} {PadLeft("alloc B/f", 12)}");

        var top = results.FrameSystems
            .OrderByDescending(x => x.Sample.MeanUs)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(20);

        foreach (var metric in top)
        {
            Console.WriteLine(FormatSampleRow(metric.Name, nameWidth, metric.Sample, "B/f"));
        }

        Console.WriteLine(FormatSampleRow("TOTAL (full EntitySystemManager.FrameUpdate)", nameWidth, results.FrameUpdateFull, "B/f"));
        Console.WriteLine("Percentiles: nearest-rank on sorted per-op samples; alloc = mean GC.GetAllocatedBytesForCurrentThread delta per FrameUpdate.");
        Console.WriteLine("Cadence: CurTick advances once every 7 frames (144 Hz client / 20 Hz server tick) via MeasureDriven.");
        Console.WriteLine(FormatSampleRow("SpriteFadeSystem [100%TICK]", nameWidth, results.SpriteFadeTickRefresh, "B/f"));
    }

    private static void PrintScenario2(BenchResults results)
    {
        Console.WriteLine();
        Console.WriteLine("=== Scenario 2: per-system Update, normal 1-tick prediction vs 4-tick resimulation (40 warmup + 160 measured) ===");
        Console.WriteLine("Flag drive: T = CurTick at scenario start. Normal: IClientGameTiming.LastRealTick=T, LastProcessedTick=T+1, CurTick=T+1, IsFirstTimePredicted=true, InSimulation=true, ApplyingState=false; one system.Update(0.05f) per iteration.");
        Console.WriteLine("Resimulation: IClientGameTiming.StartPastPrediction() sets IsFirstTimePredicted=false; LastRealTick=T, LastProcessedTick=T+4, CurTick=T+4; four system.Update(1f/45f) calls per iteration in one 4-tick burst; EndPastPrediction() and original timing values restored after the scenario.");
        Console.WriteLine("Units: Normal alloc B/t = bytes per normal tick. Resim alloc B/t = whole 4-tick burst bytes / 4.");
        Console.WriteLine($"Systems in EntitySystemManager._updateOrder: {results.UpdateSystemCount}.");

        PrintUpdateTop20(results.UpdateSystems, "Top-20 by normal 1-tick mean", false);
        Console.WriteLine();
        PrintUpdateTop20(results.UpdateSystems, "Top-20 by 4-tick resimulation burst mean", true);
    }

    private static void PrintUpdateTop20(List<UpdateSystemMetric> systems, string title, bool resim)
    {
        const int nameWidth = 46;
        Console.WriteLine();
        Console.WriteLine($"-- {title} --");
        Console.WriteLine($"{PadRight("System", nameWidth)} {PadLeft("mean us", 10)} {PadLeft("p50 us", 10)} {PadLeft("p95 us", 10)} {PadLeft("p99 us", 10)} {PadLeft("max us", 10)} {PadLeft("alloc B/t", 10)}");

        var top = systems
            .OrderByDescending(x => resim ? x.Resim.MeanUs : x.Normal.MeanUs)
            .ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(20);

        foreach (var metric in top)
        {
            var sample = resim ? metric.Resim : metric.Normal;
            var alloc = resim ? sample.AllocBytes / 4.0 : sample.AllocBytes;
            Console.WriteLine(
                $"{PadRight(metric.Name, nameWidth)} {PadLeft(F(sample.MeanUs, 2), 10)} {PadLeft(F(sample.P50Us, 2), 10)} {PadLeft(F(sample.P95Us, 2), 10)} {PadLeft(F(sample.P99Us, 2), 10)} {PadLeft(F(sample.MaxUs, 2), 10)} {PadLeft(F(alloc, 1), 10)}");
        }
    }

    private static void PrintScenario3(BenchResults results, SetupReport report)
    {
        const int nameWidth = 62;
        const int modeWidth = 20;
        Console.WriteLine();
        Console.WriteLine("=== Scenario 3: always-on client per-frame overlay/HUD passes (40 warmup + 160 measured) ===");
        Console.WriteLine("[PRODUCTION 144Hz] = real overlay Prepare/Collect method; CurTick advances once every 7 frames (144 Hz client over 20 Hz server tick).");
        Console.WriteLine("[PRODUCTION 100%TICK] = same real method with a new CurTick every frame and forceRefresh=true (100% tick-refresh worst case).");
        Console.WriteLine("[MIRRORED] = read-only mirror of the remaining HUD work inside ClientQuickBench.cs (GPU draw submission omitted).");
        Console.WriteLine("[DEBUG OVERLAY] = debug tooltip/scan workload; not always-on and excluded from the steady-state budget row.");
        Console.WriteLine($"{PadRight("Pass", nameWidth)} {PadRight("Mode", modeWidth)} {PadLeft("mean us", 11)} {PadLeft("p50 us", 11)} {PadLeft("p95 us", 11)} {PadLeft("p99 us", 11)} {PadLeft("max us", 11)} {PadLeft("alloc B/f", 12)}");

        foreach (var pass in results.MirrorPasses)
        {
            Console.WriteLine(
                $"{PadRight(pass.Name, nameWidth)} {PadRight(pass.Mode, modeWidth)} " +
                $"{PadLeft(F(pass.Sample.MeanUs, 2), 11)} {PadLeft(F(pass.Sample.P50Us, 2), 11)} {PadLeft(F(pass.Sample.P95Us, 2), 11)} {PadLeft(F(pass.Sample.P99Us, 2), 11)} {PadLeft(F(pass.Sample.MaxUs, 2), 11)} {PadLeft(F(pass.Sample.AllocBytes, 1), 12)}");
        }

        Console.WriteLine($"Production prepare counts: StatusIcon entities={results.StatusIconEntities}, icons={results.StatusIconIcons}; LampGlow visible={results.LampGlowLamps}; HeatHaze spots={results.HeatHazeSpots}.");
        Console.WriteLine($"Scene parity checks: status scanned={report.ClientStatusScanned}, with-icons={report.ClientStatusWithIcons}, icons-total={report.ClientStatusIconsTotal}; lamps-in-viewport={report.ClientLampsInViewport}; burning-with-pointlight={report.ClientBurningWithLight} (Phase 0 baseline: 91 status / 178 icons, 23 lamps, 10 burning).");
        Console.WriteLine($"Mirror sink checksum (keeps mirrored and production work live): {results.MirrorSink}");
        Console.WriteLine("Note: StatusIcon/LampGlow/HeatHaze rows call real production methods; ItemStatus mirrors Identity.Name over up to 2 hands; AudioMuffle debug row scans TileDataDict/ReverseBlockerIndicesDict and is excluded from Scenario 4 budgets.");
    }

    private static void PrintScenario4(BenchResults results, SetupReport report)
    {
        var full = results.FrameUpdateFull;
        var budgetPasses = results.MirrorPasses.Where(p => p.Budget).ToList();
        var passMean = budgetPasses.Sum(p => p.Sample.MeanUs);
        var passP99 = budgetPasses.Sum(p => p.Sample.P99Us);
        var passAlloc = budgetPasses.Sum(p => p.Sample.AllocBytes);
        var worstPasses = results.MirrorPasses.Where(p => p.Mode == "[PRODUCTION 100%TICK]").ToList();
        var worstMean = worstPasses.Sum(p => p.Sample.MeanUs);
        var worstP99 = worstPasses.Sum(p => p.Sample.P99Us);
        var worstAlloc = worstPasses.Sum(p => p.Sample.AllocBytes);

        var combinedMean = full.MeanUs + passMean;
        var combinedP99 = full.P99Us + passP99;
        var combinedAlloc = full.AllocBytes + passAlloc;

        Console.WriteLine();
        Console.WriteLine("=== Scenario 4: combined steady-state frame CPU/allocation vs 60 Hz and 144 Hz budgets ===");
        Console.WriteLine($"Estimate = Scenario 1 full FrameUpdate + sum of the {budgetPasses.Count} always-on steady-state 144Hz/always-on passes; mean is additive, p99 is the conservative sum of component p99s, alloc is additive.");
        Console.WriteLine("Steady-state budget passes = StatusIconOverlay.LampGlowOverlay/HeatHazeOverlay [PRODUCTION 144Hz] + ItemStatusPanel [MIRRORED]; AudioMuffleOverlay [DEBUG OVERLAY] and [PRODUCTION 100%TICK] rows are excluded.");
        Console.WriteLine($"{PadRight("Component", 46)} {PadLeft("mean us", 11)} {PadLeft("p99 us", 11)} {PadLeft("alloc B/f", 12)} {PadLeft("GC MB/s @60", 13)} {PadLeft("GC MB/s @144", 14)}");
        Console.WriteLine(FormatAllocRow("Full client EntitySystemManager.FrameUpdate", 46, full.MeanUs, full.P99Us, full.AllocBytes));
        Console.WriteLine(FormatAllocRow($"Always-on steady passes sum ({budgetPasses.Count} passes)", 46, passMean, passP99, passAlloc));
        Console.WriteLine(FormatAllocRow("Combined estimate", 46, combinedMean, combinedP99, combinedAlloc));

        Console.WriteLine();
        Console.WriteLine($"{PadRight("Rate", 10)} {PadLeft("budget us", 10)} {PadLeft("mean us", 10)} {PadLeft("mean headroom", 14)} {PadLeft("mean %", 9)} {PadLeft("p99 us", 10)} {PadLeft("p99 headroom", 14)} {PadLeft("p99 %", 9)} {PadLeft("GC B/frame", 11)} {PadLeft("GC MB/s", 10)}");
        PrintBudgetRow("60 Hz", 60.0, Budget60HzUs, combinedMean, combinedP99, combinedAlloc);
        PrintBudgetRow("144 Hz", 144.0, Budget144HzUs, combinedMean, combinedP99, combinedAlloc);

        Console.WriteLine($"Worst-case 100% tick-refresh production passes sum (excluded above): mean={F(worstMean, 2)} us, p99 sum={F(worstP99, 2)} us, alloc={F(worstAlloc, 1)} B/frame; with FrameUpdate mean={F(full.MeanUs + worstMean, 2)} us, p99 sum={F(full.P99Us + worstP99, 2)} us.");
        Console.WriteLine($"Budget notes: 60 Hz budget = {Budget60HzUs:F0} us, 144 Hz budget = {Budget144HzUs:F0} us; headroom = budget - estimate (positive = within budget); GC MB/s = alloc B/frame * fps / 1048576.");
        Console.WriteLine("Scenario 2 resimulation spikes are separate transient workloads and are not part of this steady-state frame budget estimate.");
    }

    private static void PrintBudgetRow(string label, double fps, double budgetUs, double meanUs, double p99Us, double allocBytes)
    {
        var meanHeadroom = budgetUs - meanUs;
        var p99Headroom = budgetUs - p99Us;
        var gcMbPerSec = allocBytes * fps / 1048576.0;
        Console.WriteLine(
            $"{PadRight(label, 10)} {PadLeft(F(budgetUs, 0), 10)} {PadLeft(F(meanUs, 2), 10)} {PadLeft(F(meanHeadroom, 2), 14)} {PadLeft(F(meanUs / budgetUs * 100.0, 1) + "%", 9)} {PadLeft(F(p99Us, 2), 10)} {PadLeft(F(p99Headroom, 2), 14)} {PadLeft(F(p99Us / budgetUs * 100.0, 1) + "%", 9)} {PadLeft(F(allocBytes, 1), 11)} {PadLeft(F(gcMbPerSec, 2), 10)}");
    }

    private static string FormatSampleRow(string name, int nameWidth, Sample sample, string allocUnit)
    {
        return $"{PadRight(name, nameWidth)} {PadLeft(F(sample.MeanUs, 2), 11)} {PadLeft(F(sample.P50Us, 2), 11)} {PadLeft(F(sample.P95Us, 2), 11)} {PadLeft(F(sample.P99Us, 2), 11)} {PadLeft(F(sample.MaxUs, 2), 11)} {PadLeft(F(sample.AllocBytes, 1), 12)}";
    }

    private static string FormatAllocRow(string name, int nameWidth, double meanUs, double p99Us, double allocBytes)
    {
        return $"{PadRight(name, nameWidth)} {PadLeft(F(meanUs, 2), 11)} {PadLeft(F(p99Us, 2), 11)} {PadLeft(F(allocBytes, 1), 12)} {PadLeft(F(allocBytes * 60.0 / 1048576.0, 2), 13)} {PadLeft(F(allocBytes * 144.0 / 1048576.0, 2), 14)}";
    }

    private static string F(double value, int decimals)
    {
        return value.ToString("F" + decimals.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
    }

    private static string PadRight(string value, int width)
    {
        if (value.Length >= width)
            return value;
        return value + new string(' ', width - value.Length);
    }

    private static string PadLeft(string value, int width)
    {
        if (value.Length >= width)
            return value;
        return new string(' ', width - value.Length) + value;
    }

    private readonly struct TimingSnapshot
    {
        private readonly bool _inSimulation;
        private readonly GameTick _curTick;
        private readonly GameTick _lastRealTick;
        private readonly GameTick _lastProcessedTick;
        private readonly bool _isFirstTimePredicted;

        public TimingSnapshot(IGameTiming timing, IClientGameTiming clientTiming)
        {
            _inSimulation = timing.InSimulation;
            _curTick = timing.CurTick;
            _lastRealTick = clientTiming.LastRealTick;
            _lastProcessedTick = clientTiming.LastProcessedTick;
            _isFirstTimePredicted = timing.IsFirstTimePredicted;
        }

        public void Restore(IGameTiming timing, IClientGameTiming clientTiming)
        {
            timing.InSimulation = _inSimulation;
            timing.CurTick = _curTick;
            clientTiming.LastRealTick = _lastRealTick;
            clientTiming.LastProcessedTick = _lastProcessedTick;

            if (timing.IsFirstTimePredicted == _isFirstTimePredicted)
                return;

            if (_isFirstTimePredicted)
            {
                if (!timing.IsFirstTimePredicted)
                    clientTiming.EndPastPrediction();
            }
            else
            {
                if (timing.IsFirstTimePredicted)
                    clientTiming.StartPastPrediction();
            }
        }
    }

    private readonly struct Sample
    {
        public readonly double MeanUs;
        public readonly double P50Us;
        public readonly double P95Us;
        public readonly double P99Us;
        public readonly double MaxUs;
        public readonly double AllocBytes;

        private Sample(double meanUs, double p50Us, double p95Us, double p99Us, double maxUs, double allocBytes)
        {
            MeanUs = meanUs;
            P50Us = p50Us;
            P95Us = p95Us;
            P99Us = p99Us;
            MaxUs = maxUs;
            AllocBytes = allocBytes;
        }

        public static Sample From(double[] timesUs, double allocBytes)
        {
            if (timesUs.Length == 0)
                return new Sample(0, 0, 0, 0, 0, allocBytes);

            var sum = 0.0;
            for (var i = 0; i < timesUs.Length; i++)
                sum += timesUs[i];

            var sorted = new double[timesUs.Length];
            Array.Copy(timesUs, sorted, timesUs.Length);
            Array.Sort(sorted);

            return new Sample(
                sum / timesUs.Length,
                Percentile(sorted, 0.50),
                Percentile(sorted, 0.95),
                Percentile(sorted, 0.99),
                sorted[^1],
                allocBytes);
        }

        private static double Percentile(double[] sorted, double percentile)
        {
            var rank = (int) Math.Ceiling(percentile * sorted.Length) - 1;
            return sorted[Math.Clamp(rank, 0, sorted.Length - 1)];
        }
    }

    private readonly struct SystemMetric
    {
        public readonly string Name;
        public readonly Sample Sample;

        public SystemMetric(string name, Sample sample)
        {
            Name = name;
            Sample = sample;
        }
    }

    private readonly struct UpdateSystemMetric
    {
        public readonly string Name;
        public readonly Sample Normal;
        public readonly Sample Resim;

        public UpdateSystemMetric(string name, Sample normal, Sample resim)
        {
            Name = name;
            Normal = normal;
            Resim = resim;
        }
    }

    private readonly struct MirrorPassMetric
    {
        public readonly string Name;
        public readonly string Mode;
        public readonly Sample Sample;
        public readonly bool Budget;

        public MirrorPassMetric(string name, string mode, Sample sample, bool budget)
        {
            Name = name;
            Mode = mode;
            Sample = sample;
            Budget = budget;
        }
    }

    private sealed class BenchResults
    {
        public Sample FrameUpdateFull;
        public Sample SpriteFadeTickRefresh;
        public int FrameUpdateSystemCount;
        public readonly List<SystemMetric> FrameSystems = new();
        public int UpdateSystemCount;
        public readonly List<UpdateSystemMetric> UpdateSystems = new();
        public readonly List<MirrorPassMetric> MirrorPasses = new();
        public long MirrorSink;
        public int StatusIconEntities;
        public int StatusIconIcons;
        public int LampGlowLamps;
        public int HeatHazeSpots;
    }

    private sealed class SetupReport
    {
        public string MapArg = "";
        public string MapSetting = "";
        public string MapPrototypeId = "";
        public string MapPath = "";
        public string ResourcesPath = "";
        public int ServerEntityCount;
        public int ClientEntityCount;
        public int ServerPlayerUid;
        public int ClientPlayerUid;
        public string ServerPlayerPosition = "";
        public string ClientPlayerPosition = "";
        public string ClientEyePosition = "";
        public float ClientEyeZoom;
        public int GridCandidates;
        public int GridUid;
        public int GridChildren;
        public int TotalGridTiles;
        public int FloorTiles;
        public int ViewportFloorTiles;
        public string SpawnCenterTile = "";
        public int SpawnCenterEntities;
        public int SelectedSpawnTiles;
        public int ExistingViewportLamps;
        public int MissingLamps;
        public int AddedLamps;
        public int SpawnedMobs;
        public int MobIdCards;
        public int SpawnedCandles;
        public int IgnitedCandles;
        public int SpawnedLoosePens;
        public int HandPensPicked;
        public int PlayerHandsBefore;
        public int PlayerHandsAfter;
        public string PlayerHands = "";
        public bool PlayerIdCard;
        public int ClientStatusScanned;
        public int ClientStatusWithIcons;
        public int ClientStatusIconsTotal;
        public int ClientLampsInViewport;
        public int ClientGasChunks;
        public int ClientFireVisuals;
        public int ClientBurningVisuals;
        public int ClientBurningWithLight;
        public int ClientHands;
        public int ClientHeldItems;
        public int ClientMuffleTiles;
        public int ClientMuffleBlockerTiles;
        public int ClientMuffleBlockers;
        public bool ClientMuffleHasPlayer;
        public bool ClientMuffleHasGrid;
    }

    /// <summary>
    /// Calls the real production overlay prepare methods and mirrors the remaining HUD/debug CPU work.
    /// GPU handle draw calls are intentionally omitted because the benchmark runs headless.
    /// </summary>
    private sealed class MirroredOverlayPasses : IDisposable
    {
        private const float FireHeatRadius = 1.4f;

        private static long _sink;
        public static long SinkChecksum => _sink;

        private readonly IEntityManager _entMan;
        private readonly IEyeManager _eyeMan;
        private readonly SharedTransformSystem _xforms;
        private readonly SharedHandsSystem _hands;
        private readonly AudioMuffleSystem _muffle;
        private readonly EntityUid _playerUid;
        private readonly StatusIconOverlay _statusOverlay;
        private readonly LampGlowOverlay _lampOverlay;
        private readonly HeatHazeOverlay _heatOverlay;

        public int LastStatusIconEntities => _statusOverlay.LastPreparedEntityCount;

        public MirroredOverlayPasses(TestPair pair, EntityUid playerUid)
        {
            var client = pair.Client;
            _entMan = client.EntMan;
            _eyeMan = client.ResolveDependency<IEyeManager>();
            _xforms = _entMan.System<SharedTransformSystem>();
            _hands = _entMan.System<SharedHandsSystem>();
            _muffle = _entMan.System<AudioMuffleSystem>();
            _playerUid = playerUid;

            var overlayManager = client.ResolveDependency<IOverlayManager>();
            if (!overlayManager.TryGetOverlay<StatusIconOverlay>(out var statusOverlay))
                throw new InvalidOperationException("StatusIconOverlay is not registered");

            _statusOverlay = statusOverlay;
            _lampOverlay = new LampGlowOverlay();
            _heatOverlay = new HeatHazeOverlay();
        }

        public (MapId MapId, Box2 WorldAABB, Box2Rotated WorldBounds, IEye Eye) GetViewport()
        {
            var eye = _eyeMan.CurrentEye;
            var center = eye.Position.Position + eye.Offset;
            var size = new Vector2(ViewportWidthPixels, ViewportHeightPixels) / EyeManager.PixelsPerMeter * eye.Zoom;
            var aabb = Box2.CenteredAround(center, size);
            var bounds = new Box2Rotated(aabb, -eye.Rotation, aabb.Center);
            var worldAabb = bounds.CalcBoundingBox();
            return (eye.Position.MapId, worldAabb, bounds, eye);
        }

        public int PrepareStatusIconsForBenchmark(MapId mapId, Box2 worldAabb, IEye eye)
        {
            return _statusOverlay.PrepareIconsForBenchmark(mapId, worldAabb, eye);
        }

        public int PrepareVisibleLampsForBenchmark(MapId mapId, Box2 worldAabb, IEye eye, bool forceRefresh)
        {
            return _lampOverlay.PrepareVisibleLampsForBenchmark(mapId, worldAabb, eye, forceRefresh);
        }

        public int CollectHeatSpotsForBenchmark(MapId mapId, Box2Rotated worldBounds, Box2 area, bool forceRefresh)
        {
            return _heatOverlay.CollectHeatSpotsForBenchmark(mapId, worldBounds, area, forceRefresh);
        }

        public static void RecordProductionSink(long value)
        {
            _sink += value;
        }

        public void RunItemStatusPass()
        {
            long localSink = 0;
            if (!_entMan.TryGetComponent<HandsComponent>(_playerUid, out var handsComp))
            {
                _sink += 1;
                return;
            }

            var handCount = Math.Min(2, handsComp.SortedHands.Count);
            for (var i = 0; i < handCount; i++)
            {
                var handId = handsComp.SortedHands[i];
                if (!_hands.TryGetHeldItem((_playerUid, handsComp), handId, out var held))
                    continue;

                var entity = held.Value;
                if (!_entMan.TryGetComponent<MetaDataComponent>(entity, out var meta) || meta.Deleted)
                    continue;

                string name;
                if (_entMan.TryGetComponent<VirtualItemComponent>(entity, out var virtualItem) &&
                    _entMan.EntityExists(virtualItem.BlockingEntity))
                {
                    name = Identity.Name(virtualItem.BlockingEntity, _entMan);
                }
                else
                {
                    name = Identity.Name(entity, _entMan);
                }

                localSink += name.Length + (name.Length > 0 ? name[0] : 0);
            }

            _sink += localSink + handCount;
        }

        public void RunAudioMufflePass()
        {
            long localSink = 0;
            _muffle.FrameUpdate(FrameDt);

            if (_muffle.ResolvePlayer() is { } player)
            {
                var playerPos = _xforms.GetMapCoordinates(player);
                if (_muffle.ResolvePlayerGrid(playerPos) is { } grid)
                {
                    var gridMatrix = _xforms.GetWorldMatrix(grid.Owner);
                    foreach (var (indices, data) in _muffle.TileDataDict)
                    {
                        var color = indices != data.Indices ? Color.Red : Color.Green;
                        color = color.WithAlpha(0.5f);
                        var box = Box2.FromDimensions(new Vector2(indices.X, indices.Y), new Vector2(1, 1));
                        localSink += (long) MathF.Round(box.Left * 16f) + (long) MathF.Round(gridMatrix.M31 * 16f);
                        localSink += (long) MathF.Round(color.A * 1000f);

                        foreach (var next in data.Next)
                            localSink += next.Indices.X + next.Indices.Y;

                        if (data.Previous == null)
                            continue;

                        localSink += data.Previous.Indices.X + data.Previous.Indices.Y;
                    }
                }
            }

            foreach (var (tile, blockers) in _muffle.ReverseBlockerIndicesDict)
            {
                var totalCost = _muffle.GetTotalTileCost(tile);
                localSink += (long) MathF.Round(totalCost * 1000f) + blockers.Count;
                foreach (var blocker in blockers)
                {
                    if (!_entMan.EntityExists(blocker.Owner))
                        continue;

                    localSink += (long) MathF.Round(AudioMuffleSystem.GetBlockerCost(blocker.Comp) * 1000f);
                }
            }

            localSink += _muffle.TileDataDict.Count;
            _sink += localSink;
        }

        public void Dispose()
        {
            _lampOverlay.Dispose();
            _heatOverlay.Dispose();
        }
    }
}
