// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.MisandryBox.Thunderdome;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Station;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ThunderdomeLoadoutTest
{
    [Test]
    public async Task NewLoadoutsEquipTheirAdvertisedWeaponsOverBaseGear()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var rule = em.GetComponent<ThunderdomeRuleComponent>(em.SpawnAttachedTo("ThunderdomeRule", map.GridCoords));
            var spawning = server.System<SharedStationSpawningSystem>();
            var inventory = server.System<InventorySystem>();
            foreach (var id in new[] { "FireAxe", "Enforcer", "Viper", "Cobra", "LaserCarbine" })
            {
                var entry = rule.WeaponLoadouts.Single(w => w.Gear == "Thunderdome" + id);
                var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                spawning.EquipStartingGear(mob, rule.Gear);
                spawning.EquipStartingGear(mob, entry.Gear);
                Assert.That(inventory.TryGetSlotEntity(mob, "suitstorage", out var item), Is.True, id);
                var stored = em.GetComponent<MetaDataComponent>(item!.Value).EntityPrototype!.ID;
                if (id == "LaserCarbine")
                {
                    Assert.That(stored, Is.EqualTo("PortableRecharger"));
                    var held = server.System<SharedHandsSystem>().EnumerateHeld(mob).Single();
                    Assert.That(em.GetComponent<MetaDataComponent>(held).EntityPrototype!.ID, Is.EqualTo(entry.Sprite));
                }
                else
                    Assert.That(stored, Is.EqualTo(entry.Sprite));
            }
        });
        await pair.CleanReturnAsync();
    }
}
