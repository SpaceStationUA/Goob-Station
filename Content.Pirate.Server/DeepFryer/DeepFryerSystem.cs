// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

using Robust.Shared.Prototypes;
using System.Linq;
using Content.Shared.Storage.Components;
using Robust.Shared.Containers;
using Content.Shared.Body.Components;
using Content.Shared.Mind.Components;
using Content.Shared.NameModifier.EntitySystems;

using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Tag;
using Content.Shared._Pirate.Knowledge;
using Content.Pirate.Shared.DeepFryer;
using Content.Pirate.Shared.DeepFryer.Components;
using Content.Pirate.Shared.DeepFryer.Systems;

namespace Content.Pirate.Server.DeepFryer;

public sealed partial class DeepFryerSystem : SharedDeepFryerSystem
{
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly TagSystem _tags = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly NameModifierSystem _names = default!;
    [Dependency] private readonly Content.Shared.Popups.SharedPopupSystem _popup = default!;

    private static readonly ProtoId<DamageTypePrototype> Heat = "Heat";

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<ActiveDeepFryerComponent, DeepFryerComponent, EntityStorageComponent>();
        while (query.MoveNext(out var uid, out _, out var comp, out var storage))
        {
            if (storage.Open || !_solution.TryGetSolution(uid, comp.FryerSolutionContainer, out var bath, out var liquid)
                || liquid.Volume <= 0)
            {
                Deactivate((uid, comp));
                continue;
            }

            _solution.AddThermalEnergyClamped(bath.Value, comp.HeatToAddToSolution * frameTime, 293f, comp.MaxHeat);
            if (storage.Contents.ContainedEntities.Count == 0)
                continue;

            // Pirate: only process entities that are still in this fryer. The door can be
            // opened, or contents removed by other systems, before a cycle completes.
            foreach (var item in storage.Contents.ContainedEntities.ToArray())
            {
                if (HasComp<DamageableComponent>(item) && !HasComp<DeepFryerImmuneComponent>(item)
                    && (HasComp<BodyComponent>(item) || CanFry(item)))
                    _damageable.TryChangeDamage(item, new DamageSpecifier(_prototypes.Index(Heat), comp.HeatDamage * frameTime));
            }

            if (_timing.CurTime < comp.FryFinishTime)
                continue;

            comp.FryFinishTime = _timing.CurTime + comp.TimeToDeepFry;
            CookBatch((uid, comp), bath.Value, storage);
            _popup.PopupEntity(Loc.GetString("deep-fryer-item-cooked"), uid);
        }
    }

    private void CookBatch(Entity<DeepFryerComponent> fryer, Entity<SolutionComponent> bath, EntityStorageComponent storage)
    {
        var items = storage.Contents.ContainedEntities.Where(CanFry).ToList();
        foreach (var recipe in _prototypes.EnumeratePrototypes<DeepFryerRecipePrototype>())
        {
            var count = 0;
            while (TryCookRecipe(fryer, items, recipe, bath))
                count++;

            if (count > 0 && fryer.Comp.LastUser is { } user && Exists(user))
            {
                var cooked = new CookedFoodEvent(user, recipe.Result, count);
                RaiseLocalEvent(user, ref cooked);
            }
        }

        // A new dish absorbs oil in the same cycle, but is never another recipe's ingredient.
        foreach (var item in storage.Contents.ContainedEntities.ToArray())
        {
            if (!CanFry(item))
                continue;

            if (HasComp<DeepFriedComponent>(item))
            {
                Spawn(fryer.Comp.AshedItemToSpawn, Transform(fryer).Coordinates);
                QueueDel(item);
                continue;
            }

            Fry(item, fryer, bath);
        }
    }

    private bool CanFry(EntityUid item)
    {
        if (TerminatingOrDeleted(item) || HasComp<DeepFryerImmuneComponent>(item) ||
            HasComp<MindContainerComponent>(item) || HasComp<BodyComponent>(item))
            return false;

        // A bag or a gun with something inside must not destroy, consume or cook
        // its contents. Solution entities are part of the item itself.
        if (!TryComp<ContainerManagerComponent>(item, out var manager))
            return true;

        foreach (var container in _containers.GetAllContainers(item, manager))
        {
            foreach (var child in container.ContainedEntities)
            {
                if (!HasComp<SolutionComponent>(child))
                    return false;
            }
        }

        return true;
    }

    private bool TryCookRecipe(Entity<DeepFryerComponent> fryer, List<EntityUid> items,
        DeepFryerRecipePrototype recipe, Entity<SolutionComponent> bath)
    {
        var ingredients = new HashSet<EntityUid>();
        foreach (var (tag, amount) in recipe.Items)
        {
            var remaining = amount;
            foreach (var uid in items)
            {
                if (remaining <= 0)
                    break;

                if (!HasComp<DeepFriedComponent>(uid) && _tags.HasTag(uid, tag) && ingredients.Add(uid))
                    remaining--;
            }

            if (remaining != 0)
                return false;
        }

        if (ingredients.Count == 0)
            return false;

        // Reserve ingredients and oil first, including mixed types of oil. Never charge
        // a partial batch, or use one reagent twice for overlapping requirements.
        var solution = bath.Comp.Solution;
        var reserved = new Dictionary<ProtoId<ReagentPrototype>, FixedPoint2>();
        foreach (var cost in recipe.Reagents)
        {
            var needed = cost.Quantity;
            foreach (var reagent in cost.Allowed)
            {
                var used = reserved.GetValueOrDefault(reagent);
                var found = solution.GetTotalPrototypeQuantity(reagent) - used;
                if (found <= 0)
                    continue;

                var take = FixedPoint2.Min(needed, found);
                reserved[reagent] = used + take;
                needed -= take;
                if (needed == 0)
                    break;
            }

            if (needed != 0)
                return false;
        }

        foreach (var item in ingredients)
        {
            items.Remove(item);
            Del(item);
        }

        foreach (var (reagent, amount) in reserved)
            solution.RemoveReagent(reagent, amount, ignoreReagentData: true);

        _solution.UpdateChemicals(bath);
        SpawnInContainerOrDrop(recipe.Result, fryer.Owner, SharedEntityStorageSystem.ContainerName);
        return true;
    }

    private void Fry(EntityUid item, Entity<DeepFryerComponent> fryer, Entity<SolutionComponent> bath)
    {
        var comp = fryer.Comp;
        if (!_solution.EnsureSolutionEntity(item, comp.SolutionContainer, out var food, 15))
            return;

        EntityManager.AddComponents(item, comp.ComponentsToAdd, false);
        EntityManager.RemoveComponents(item, comp.ComponentsToRemove);
        EntityManager.AddComponents(item, comp.ComponentsToAddObjects, false);
        EntityManager.RemoveComponents(item, comp.ComponentsToRemoveObjects);

        var oldName = Name(item);
        var ev = new EntityRenamedEvent(item, oldName, Loc.GetString("deep-fried-item", ("name", oldName)));
        RaiseLocalEvent(item, ref ev, true);
        _names.RefreshNameModifiers(item);

        var oil = _solution.SplitSolution(bath, comp.SolutionSpentPerFry);
        _solution.SetCapacity(food.Value, food.Value.Comp.Solution.MaxVolume + oil.Volume);
        _solution.AddSolution(food.Value, oil);
    }
}
