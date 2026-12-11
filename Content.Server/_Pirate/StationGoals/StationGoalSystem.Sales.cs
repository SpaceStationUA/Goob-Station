// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14#7400.

using System.Linq;
using Content.Server.Cargo.Systems;
using Content.Server.Nutrition.Components;
using Content.Shared._Pirate.StationGoals;
using Content.Shared.Nutrition.Components;
using Content.Shared.Stacks;
using Content.Shared.Tools.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.StationGoals;

public sealed partial class StationGoalSystem
{
    [Dependency] private EntityWhitelistSystem _whitelist = default!;

    [Dependency] private IComponentFactory _factory = default!;

    private readonly HashSet<EntityUid> _soldItems = new();

    private HashSet<string>? _foodPieces;

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (args.WasModified<EntityPrototype>())
            _foodPieces = null;
    }

    private bool IsWholeDish(EntityUid uid)
    {
        // Assembled burgers, tacos and skewers can keep the original base item.
        if (TryComp<FoodSequenceStartPointComponent>(uid, out var sequence))
            return sequence.FoodLayers.Count > 0;

        if (MetaData(uid).EntityPrototype?.ID is not { } id)
            return false;

        // Edible also covers crayons and drinks. FoodBase and its intermediate parents are abstract.
        if (!_proto.EnumerateAllParents<EntityPrototype>(id).Any(parent => parent.id == "FoodBase"))
            return false;

        // A whole steak can itself be cut from a larger slab.
        if (HasComp<SliceableFoodComponent>(uid))
            return true;

        if (_foodPieces == null)
        {
            _foodPieces = new HashSet<string>();
            foreach (var proto in _proto.EnumeratePrototypes<EntityPrototype>())
            {
                if (proto.Abstract || !proto.Components.ContainsKey("Edible"))
                    continue;

                // Pirate bread, pies and cakes use SliceableFood rather than ToolRefinable.
                if (proto.TryComp<SliceableFoodComponent>(out var food, _factory) && food.Slice is { } slice)
                    _foodPieces.Add(slice.Id);

                if (!proto.TryComp<ToolRefinableComponent>(out var refinable, _factory))
                    continue;

                foreach (var entry in refinable.RefineResult)
                {
                    if (entry.PrototypeId is { } piece)
                        _foodPieces.Add(piece.Id);
                }
            }
        }

        return !_foodPieces.Contains(id);
    }

    private void OnEntitySold(ref EntitySoldEvent args)
    {
        if (!TryComp<StationGoalsComponent>(args.Station, out var comp) || comp.Active.Count == 0)
            return;

        _soldItems.Clear();
        foreach (var sold in args.Sold)
            CollectItems(sold);

        var changed = false;
        foreach (var active in comp.Active)
        {
            if (!_proto.Resolve(active.Goal, out var goal))
                continue;

            for (var i = 0; i < goal.Objectives.Count; i++)
            {
                if (goal.Objectives[i] is SellGoalObjective sell)
                    changed |= CountSold(sell, active.Progress[i], goal.ID == "FoodSupply");
            }
        }

        if (changed)
            CheckGoals((args.Station, comp));
    }

    private void CollectItems(EntityUid uid)
    {
        if (!_soldItems.Add(uid))
            return;

        if (!TryComp<ContainerManagerComponent>(uid, out var manager))
            return;

        foreach (var container in manager.Containers.Values)
        {
            foreach (var contained in container.ContainedEntities)
                CollectItems(contained);
        }
    }

    private bool CountSold(SellGoalObjective sell, StationGoalObjectiveProgress progress, bool requireWholeDish)
    {
        var changed = false;
        foreach (var item in _soldItems)
        {
            if (!_whitelist.IsValid(sell.Whitelist, item)
                || _whitelist.IsWhitelistPass(sell.Blacklist, item)
                || requireWholeDish && !IsWholeDish(item))
                continue;

            var units = TryComp<StackComponent>(item, out var stack) ? stack.Count : 1;
            var kind = sell.Kinds > 1 ? MetaData(item).EntityPrototype?.ID ?? string.Empty : string.Empty;
            progress.Kinds[kind] = progress.Kinds.GetValueOrDefault(kind) + units;
            changed = true;
        }

        if (!changed)
            return false;

        progress.Value = sell.Kinds > 1
            ? progress.Kinds.Count(k => k.Value >= sell.Amount)
            : progress.Kinds.GetValueOrDefault(string.Empty);

        return true;
    }
}
