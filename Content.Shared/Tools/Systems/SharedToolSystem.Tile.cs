// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Database;
using Content.Shared.Fluids.Components;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Content.Shared.Timing;
using Content.Shared.Tools.Components;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Network;
using Robust.Shared.Random; // Pirate: snowballs
using System.Numerics; // Pirate: snowballs
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;

namespace Content.Shared.Tools.Systems;

public abstract partial class SharedToolSystem
{
    [Dependency] private readonly INetManager _net = default!;

    public void InitializeTile()
    {
        SubscribeLocalEvent<ToolTileCompatibleComponent, AfterInteractEvent>(OnToolTileAfterInteract);
        SubscribeLocalEvent<ToolTileCompatibleComponent, TileToolDoAfterEvent>(OnToolTileComplete);
    }

    private void OnToolTileAfterInteract(Entity<ToolTileCompatibleComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || args.Target != null && !HasComp<PuddleComponent>(args.Target))
            return;

        args.Handled = UseToolOnTile((ent, ent, null), args.User, args.ClickLocation);
    }

    private void OnToolTileComplete(Entity<ToolTileCompatibleComponent> ent, ref TileToolDoAfterEvent args)
    {
        var comp = ent.Comp;
        if (args.Handled || args.Cancelled)
            return;

        if (!TryComp<ToolComponent>(ent, out var tool))
            return;

        var gridUid = GetEntity(args.Grid);
        if (!TryComp<MapGridComponent>(gridUid, out var grid))
        {
            Log.Error("Attempted use tool on a non-existent grid?");
            return;
        }

        var tileRef = _maps.GetTileRef(gridUid, grid, args.GridTile);
        var coords = _maps.ToCoordinates(tileRef, grid);
        if (comp.RequiresUnobstructed && _turfs.IsTileBlocked(gridUid, tileRef.GridIndices, CollisionGroup.MobMask))
            return;

        if (!TryDeconstructWithToolQualities(tileRef, tool.Qualities))
            return;

        AdminLogger.Add(
            LogType.LatticeCut,
            LogImpact.Medium,
            $"{ToPrettyString(args.User):player} used {ToPrettyString(ent)} to edit the tile at {coords}");
        args.Handled = true;
    }

    private bool UseToolOnTile(Entity<ToolTileCompatibleComponent?, ToolComponent?> ent, EntityUid user, EntityCoordinates clickLocation)
    {
        if (!Resolve(ent, ref ent.Comp1, ref ent.Comp2, false))
            return false;

        if (TryComp(ent, out UseDelayComponent? delay) && _delay.IsDelayed((ent.Owner, delay))) // Goobstation
            return false;

        var comp = ent.Comp1!;
        var tool = ent.Comp2!;

        if (!_maps.TryFindGridAt(_transformSystem.ToMapCoordinates(clickLocation), out var gridUid, out var mapGrid))
            return false;

        var tileRef = _maps.GetTileRef(gridUid, mapGrid, clickLocation);
        var tileDef = (ContentTileDefinition) _tileDefManager[tileRef.Tile.TypeId];

        if (!tool.Qualities.Overlaps(tileDef.DeconstructTools))
            return false;

        var digSnow = tool.Qualities.Contains("Digging") && IsSnowTile(tileDef.ID); // Pirate: snowballs
        if (string.IsNullOrWhiteSpace(tileDef.BaseTurf) && !digSnow) // Pirate: snowballs, digging leaves the snow tile in place
            return false;

        if (comp.RequiresUnobstructed && _turfs.IsTileBlocked(gridUid, tileRef.GridIndices, CollisionGroup.MobMask))
            return false;

        var coordinates = _maps.GridTileToLocal(gridUid, mapGrid, tileRef.GridIndices);
        if (!InteractionSystem.InRangeUnobstructed(user, coordinates, popup: false))
            return false;

        var args = new TileToolDoAfterEvent(GetNetEntity(gridUid), tileRef.GridIndices);
        var multiplier = digSnow ? 2f : tileDef.DeconstructTimeMultiplier; // Pirate: snowballs
        UseTool(ent, user, ent, comp.Delay * multiplier, tool.Qualities, args, out _, toolComponent: tool); // Goob edit // Pirate: snowballs
        return true;
    }

    public bool TryDeconstructWithToolQualities(TileRef tileRef, HashSet<ProtoId<ToolQualityPrototype>> withToolQualities)
    {
        var tileDef = (ContentTileDefinition) _tileDefManager[tileRef.Tile.TypeId];
        if (withToolQualities.Overlaps(tileDef.DeconstructTools))
        {
            #region Pirate: snowballs
            if (withToolQualities.Contains("Digging") && IsSnowTile(tileDef.ID))
            {
                if (!_net.IsClient)
                    SpawnSnowDrop(tileRef);
                return true;
            }
            #endregion
            // don't do this on the client or else the tile entity spawn mispredicts and looks horrible
            return _net.IsClient || _tiles.DeconstructTile(tileRef);
        }
        return false;
    }

    #region Pirate: snowballs
    [Dependency] private IRobustRandom _snowRandom = default!;

    private void SpawnSnowDrop(TileRef tileRef)
    {
        var grid = Comp<MapGridComponent>(tileRef.GridUid);
        var bounds = grid.TileSize - 0.2f;
        var coords = _maps.GridTileToLocal(tileRef.GridUid, grid, tileRef.GridIndices)
            .Offset(new Vector2((_snowRandom.NextFloat() - 0.5f) * bounds, (_snowRandom.NextFloat() - 0.5f) * bounds));
        var drop = SpawnAtPosition("PirateMaterialSnow2", coords);
        _transformSystem.SetLocalRotation(drop, _snowRandom.NextDouble() * Math.Tau);
    }

    private static bool IsSnowTile(string id)
    {
        return id is "FloorSnow" or "FloorSnowBorderless" or "FloorSnowDug" or "FloorAstroSnow" or "PlatingSnow";
    }
    #endregion
}
