// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: local plan placement inspired by Starlight #5649.

using System.Linq;
using System.Numerics;
using Content.Shared.Construction.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Client.Placement.Modes;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client.Construction;

// The plan already contains an entire grid of structures. Never repeat it per tile of a selection.
public sealed class PiratePlanPlacementMode(PlacementManager manager) : SnapgridCenter(manager)
{
    public override bool HasGridMode => false;
    public override bool HasLineMode => false;
}

public sealed partial class ConstructionSystem
{
    internal ConstructionPlan? SavePlan(string note)
    {
        if (_playerManager.LocalEntity is not { } user)
            return null;

        var player = Transform(user);
        if ((player.GridUid ?? player.MapUid) is not { } frame)
            return null;

        // Use one coordinate frame so rotated/moving grids don't distort the plan.
        var parts = new List<ConstructionPlan.Part>();
        var frameAngle = _transformSystem.GetWorldRotation(frame);
        foreach (var uid in _ghosts.Values)
        {
            if (!TryComp<ConstructionGhostComponent>(uid, out var ghost) || ghost.Prototype is not { } recipe)
                continue;

            var transform = Transform(uid);
            if ((transform.GridUid ?? transform.MapUid) != frame)
                continue;

            var position = _transformSystem.ToCoordinates(frame, _transformSystem.GetMapCoordinates(uid, transform));
            var angle = _transformSystem.GetWorldRotation(transform) - frameAngle;
            parts.Add(new ConstructionPlan.Part(recipe.ID, position.Position, angle.GetDir()));
        }

        if (parts.Count == 0)
        {
            _popupSystem.PopupCursor(Loc.GetString("pirate-plan-empty"));
            return null;
        }

        var anchor = parts.MinBy(p => (p.Offset.Y, p.Offset.X)).Offset;
        var origin = new Vector2(MathF.Floor(anchor.X) + 0.5f, MathF.Floor(anchor.Y) + 0.5f);
        if (parts.Count > ConstructionPlan.MaxEntries || note.Length > ConstructionPlan.MaxNote ||
            parts.Any(p => Vector2.Abs(p.Offset - origin) is { X: > 256 } or { Y: > 256 }))
        {
            _popupSystem.PopupCursor(Loc.GetString("pirate-plan-limit"));
            return null;
        }

        var result = new ConstructionPlan { Note = note };
        foreach (var part in parts)
            result.Entries.Add(part with { Offset = part.Offset - origin });
        return result;
    }

    internal bool BeginPlan(ConstructionPlan plan)
    {
        var parts = new List<(ConstructionPlan.Part Part, ConstructionPrototype Recipe, EntityPrototype Target)>();
        foreach (var part in plan.Entries)
        {
            if (PrototypeManager.TryIndex<ConstructionPrototype>(part.Recipe, out var recipe) &&
                recipe.Type == ConstructionType.Structure && CanPlacePart(recipe) &&
                TryGetRecipePrototype(part.Recipe, out var targetId) &&
                PrototypeManager.TryIndex<EntityPrototype>(targetId, out var target))
            {
                var offset = recipe.PlacementMode is "SnapgridCenter" or "AlignAtmosPipeLayers"
                    ? new Vector2(MathF.Round(part.Offset.X), MathF.Round(part.Offset.Y))
                    : part.Offset;
                parts.Add((part with { Offset = offset }, recipe, target));
            }
        }

        if (parts.Count == 0)
        {
            _popupSystem.PopupCursor(Loc.GetString("pirate-plan-unavailable"));
            return false;
        }

        _placement.Direction = Direction.South;
        _placement.BeginPlacing(new PlacementInformation { PlacementOption = nameof(PiratePlanPlacementMode) },
            new PlanPlacement(this, parts, plan.Entries.Count));
        return true;
    }

    private bool CanPlacePart(ConstructionPrototype recipe)
    {
        if (!recipe.Hide)
            return CanUseRecipe(recipe, false);

        // The second and third pipe layers are selected indirectly by the normal pipe tool.
        if (recipe.PlacementMode != "AlignAtmosPipeLayers")
            return false;

        foreach (var id in recipe.AlternativePrototypes)
        {
            if (PrototypeManager.Resolve(id, out var main) && !main.Hide &&
                main.PlacementMode == recipe.PlacementMode && main.Graph == recipe.Graph &&
                main.AlternativePrototypes.Any(alt => alt.Id == recipe.ID) && CanUseRecipe(main, false))
                return CanUseRecipe(recipe, false, allowLayer: true);
        }

        return false;
    }

    private sealed class PlanPlacement(
        ConstructionSystem system,
        List<(ConstructionPlan.Part Part, ConstructionPrototype Recipe, EntityPrototype Target)> parts,
        int total) : PlacementHijack
    {
        private readonly HashSet<EntityCoordinates> _occupied = [];
        private readonly Dictionary<string, bool> _allowed = [];

        public override void StartHijack(PlacementManager manager)
        {
            base.StartHijack(manager);
            manager.CurrentTextures = [];
            if (manager.CurrentPlacementOverlayEntity is not { } overlay ||
                !system.TryComp<SpriteComponent>(overlay, out var sprite))
                return;

            // Some icons require a temporary entity. Resolve each distinct prototype only once.
            foreach (var group in parts.GroupBy(p => p.Target.ID))
            {
                var textures = system._sprite.GetPrototypeTextures(group.First().Target).ToArray();
                foreach (var (part, _, _) in group)
                foreach (var provider in textures)
                {
                    var layer = system._sprite.AddTextureLayer((overlay, sprite), provider.Default);
                    system._sprite.LayerSetOffset((overlay, sprite), layer, part.Offset);
                    system._sprite.LayerSetRotation((overlay, sprite), layer, part.Direction.ToAngle());
                }
            }
        }

        public override bool HijackPlacementRequest(EntityCoordinates coordinates)
        {
            _allowed.Clear();
            _occupied.Clear();
            foreach (var uid in system._ghosts.Values)
                _occupied.Add(system.Transform(uid).Coordinates);

            var rotation = Manager.Direction.ToAngle();
            var placed = 0;
            foreach (var (part, recipe, _) in parts)
            {
                if (!_allowed.TryGetValue(recipe.ID, out var allowed))
                    _allowed[recipe.ID] = allowed = system.CanPlacePart(recipe);

                if (!allowed)
                    continue;

                var location = coordinates.Offset(rotation.RotateVec(part.Offset));
                var direction = recipe.CanRotate ? (part.Direction.ToAngle() + rotation).GetDir() : Direction.South;
                if (!system.TrySpawnGhost(recipe, location, direction, out _, _occupied))
                    continue;

                _occupied.Add(location);
                placed++;
            }

            if (placed < total)
                system._popupSystem.PopupCursor(system.Loc.GetString("pirate-plan-placed", ("placed", placed), ("total", total)));
            return true;
        }
    }
}
