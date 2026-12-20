// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Shitmed.Targeting;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Inventory;

namespace Content.IntegrationTests.Tests._Pirate.ModularSuit;

[TestFixture]
public sealed class ModularHelmetArmorTest
{
    [TestCase("ClothingModularHelmetSyndicate")]
    [TestCase("ClothingModularHelmetElite")]
    public async Task HelmetHalvesDamageOnlyToTheHead(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var wearer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var helmet = em.SpawnAttachedTo(prototype, map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(wearer, helmet, "head", silent: true, force: true), Is.True);

            foreach (var type in new[] { "Blunt", "Slash", "Piercing", "Heat" })
            {
                float DamageTo(TargetBodyPart part)
                {
                    var damage = new DamageSpecifier { DamageDict = { { type, 20 } } };
                    var ev = new DamageModifyEvent(wearer, damage, targetPart: part);
                    em.EventBus.RaiseLocalEvent(wearer, ev);
                    return ev.Damage.DamageDict[type].Float();
                }

                Assert.That(DamageTo(TargetBodyPart.Head), Is.EqualTo(10f), type);
                Assert.That(DamageTo(TargetBodyPart.Chest), Is.EqualTo(20f), type);
            }
        });
        await pair.CleanReturnAsync();
    }
}
