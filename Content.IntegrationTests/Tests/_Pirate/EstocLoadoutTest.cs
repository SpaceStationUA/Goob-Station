// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Roles;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class EstocLoadoutTest
{
    [Test]
    public async Task EstocLoadoutsIncludeCompatibleMagazines()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            var guns = server.System<SharedGunSystem>();
            var dome = server.ProtoMan.Index<StartingGearPrototype>("ThunderdomeEstoc");
            var marksman = server.ProtoMan.Index<StartingGearPrototype>("GunGameSyndicateMarksman");
            var rifle = em.SpawnEntity("WeaponRifleEstoc", map.GridCoords);
            var spares = dome.Storage["back"];
            Assert.That(spares, Has.Count.EqualTo(4));
            foreach (var prototype in spares.Append(marksman.Equipment["pocket1"]).Append(marksman.Equipment["pocket2"]))
            {
                var magazine = em.SpawnEntity(prototype.Id, map.GridCoords);
                Assert.That(guns.GetAmmoCount(magazine), Is.GreaterThan(0));
                Assert.That(slots.TryEject(rifle, "gun_magazine", null, out _, doAfter: false), Is.True);
                Assert.That(slots.TryInsert(rifle, "gun_magazine", magazine, null), Is.True, prototype.Id);
            }

            var containers = server.System<SharedContainerSystem>();
            int Count(EntityUid bag, string prototype) => containers.GetContainer(bag, "storagebase").ContainedEntities
                .Count(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == prototype);

            var bundle = em.SpawnEntity("ClothingBackpackDuffelSyndicateFilledRifle", map.GridCoords);
            var ammo = em.SpawnEntity("ClothingBackpackDuffelSyndicateAmmoFilled", map.GridCoords);
            Assert.That(Count(bundle, "MagazineLightRifle"), Is.EqualTo(2));
            Assert.That(Count(ammo, "MagazineLightRifle"), Is.EqualTo(3));
            Assert.That(Count(ammo, "MagazineRifle"), Is.EqualTo(3), "M-90gl");
        });
        await pair.CleanReturnAsync();
    }
}
