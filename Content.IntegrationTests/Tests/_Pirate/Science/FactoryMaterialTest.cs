// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using Content.Goobstation.Shared.Factory.Filters;
using Content.Pirate.Shared.Factory;
using Content.Server.Construction;
using Content.Shared.Construction.Components;
using Content.Shared.Research.Prototypes;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Science;

[TestFixture]
public sealed class FactoryMaterialTest
{
    [Test]
    public async Task FactoryFiltersRawMaterialsAndInvertsSelections()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var filters = server.System<AutomationFilterSystem>();
        await server.WaitAssertion(() =>
        {
            var filter = em.SpawnEntity("AutomationFilterMaterial", map.GridCoords);
            var steel = em.SpawnEntity("SheetSteel1", map.GridCoords);
            var glass = em.SpawnEntity("SheetGlass1", map.GridCoords);
            var wrench = em.SpawnEntity("Wrench", map.GridCoords);
            Assert.That(filters.IsAllowed(filter, steel), Is.True);
            Assert.That(filters.IsAllowed(filter, glass), Is.True);
            Assert.That(filters.IsAllowed(filter, wrench), Is.False);

            var comp = em.GetComponent<MaterialFilterComponent>(filter);
            comp.Whitelist.Add("Steel");
            Assert.That(filters.IsAllowed(filter, steel), Is.True);
            Assert.That(filters.IsAllowed(filter, glass), Is.False);
            comp.Inverted = true;
            Assert.That(filters.IsAllowed(filter, steel), Is.False);
            Assert.That(filters.IsAllowed(filter, glass), Is.True);
            Assert.That(filters.IsAllowed(filter, wrench), Is.True);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FactoryFlatpacksCoverBoardAndPackingCosts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var flatpacks = server.System<FlatpackSystem>();
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnAttachedTo("MachineFlatpacker", map.GridCoords);
            var creator = (uid, em.GetComponent<FlatpackCreatorComponent>(uid));

            foreach (var machine in new[] { "RoboticArm", "Constructor", "Interactor" })
            {
                var recipe = server.ProtoMan.Index<LatheRecipePrototype>(machine + "FlatPack");
                var pack = em.SpawnAttachedTo(recipe.Result?.Id, map.GridCoords);
                Assert.That(em.GetComponent<FlatpackComponent>(pack).Entity?.Id, Is.EqualTo(machine));
                Assert.That(recipe.ApplyMaterialDiscount, Is.False, recipe.ID);

                var boardRecipe = server.ProtoMan.Index<LatheRecipePrototype>(machine + "Circuitboard");
                var board = em.SpawnAttachedTo(boardRecipe.Result?.Id, map.GridCoords);
                Assert.That(flatpacks.TryGetFlatpackCreationCost(creator, board, out var cost), Is.True, recipe.ID);

                // The flatpacker returns negative material deltas and consumes the board separately.
                foreach (var (material, amount) in boardRecipe.Materials)
                    cost[material.Id] = cost.GetValueOrDefault(material.Id) - amount;

                foreach (var (material, delta) in cost)
                {
                    recipe.Materials.TryGetValue(material, out var amount);
                    Assert.That(amount, Is.GreaterThanOrEqualTo(-delta), $"{recipe.ID} / {material}");
                }
            }
        });

        await pair.CleanReturnAsync();
    }
}
