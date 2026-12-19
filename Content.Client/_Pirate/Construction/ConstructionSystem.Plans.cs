// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: local plan placement inspired by Starlight #5649.

using System.Linq;
using System.Numerics;
using Content.Shared.Construction.Prototypes;
using Robust.Client.GameObjects;
using Robust.Client.Placement;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Client.Construction;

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
                recipe.Type == ConstructionType.Structure && CanUseRecipe(recipe, false) &&
                TryGetRecipePrototype(part.Recipe, out var targetId) &&
                PrototypeManager.TryIndex<EntityPrototype>(targetId, out var target))
                parts.Add((part, recipe, target));
        }

        if (parts.Count == 0)
        {
            _popupSystem.PopupCursor(Loc.GetString("pirate-plan-unavailable"));
            return false;
        }

        _placement.Direction = Direction.South;
        _placement.BeginPlacing(new PlacementInformation { PlacementOption = "SnapgridCenter" },
            new PlanPlacement(this, parts, plan.Entries.Count));
        return true;
    }

    private sealed class PlanPlacement(
        ConstructionSystem system,
        List<(ConstructionPlan.Part Part, ConstructionPrototype Recipe, EntityPrototype Target)> parts,
        int total) : PlacementHijack
    {
        public override void StartHijack(PlacementManager manager)
        {
            base.StartHijack(manager);
            manager.CurrentTextures = [];
            if (manager.CurrentPlacementOverlayEntity is not { } overlay ||
                !system.TryComp<SpriteComponent>(overlay, out var sprite))
                return;

            // Build the preview once. Reuse prototype icons instead of spawning dummy machines.
            foreach (var (part, _, target) in parts)
            {
                foreach (var provider in system._sprite.GetPrototypeTextures(target))
                {
                    var layer = system._sprite.AddTextureLayer((overlay, sprite), provider.Default);
                    system._sprite.LayerSetOffset((overlay, sprite), layer, part.Offset);
                    system._sprite.LayerSetRotation((overlay, sprite), layer, part.Direction.ToAngle());
                }
            }
        }

        public override bool HijackPlacementRequest(EntityCoordinates coordinates)
        {
            var rotation = Manager.Direction.ToAngle();
            var placed = 0;
            foreach (var (part, recipe, _) in parts)
            {
                var direction = (part.Direction.ToAngle() + rotation).GetDir();
                if (system.CanUseRecipe(recipe, false) &&
                    system.TrySpawnGhost(recipe, coordinates.Offset(rotation.RotateVec(part.Offset)), direction, out _))
                    placed++;
            }

            if (placed < total)
                system._popupSystem.PopupCursor(Loc.GetString("pirate-plan-placed", ("placed", placed), ("total", total)));
            return true;
        }
    }
}
