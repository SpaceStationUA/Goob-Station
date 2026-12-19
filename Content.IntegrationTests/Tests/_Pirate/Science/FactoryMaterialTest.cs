// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Factory.Filters;
using Content.Pirate.Shared.Factory;
using Content.Shared.Construction.Components;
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

            foreach (var machine in new[] { "RoboticArm", "Constructor", "Interactor" })
            {
                var pack = em.SpawnEntity(machine + "FlatPack", map.GridCoords);
                Assert.That(em.GetComponent<FlatpackComponent>(pack).Entity?.Id, Is.EqualTo(machine));
            }
        });

        await pair.CleanReturnAsync();
    }
}
