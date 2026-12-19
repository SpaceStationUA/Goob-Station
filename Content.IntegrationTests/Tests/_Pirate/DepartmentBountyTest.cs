// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Server.Cargo.Systems;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Mind;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class DepartmentBountyTest
{
    [Test]
    public async Task LivestockMustBeAliveOfTheRightKindAndUnoccupied()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var cargo = server.System<CargoSystem>();
            var hen = em.SpawnAttachedTo("MobWhiteHen", map.GridCoords);
            var rooster = em.SpawnAttachedTo("MobWhiteRooster", map.GridCoords);
            var henEntry = server.ProtoMan.Index<CargoBountyPrototype>("BountyRanchingHen").Entries.Single();
            var roosterEntry = server.ProtoMan.Index<CargoBountyPrototype>("BountyRanchingRooster").Entries.Single();
            Assert.That(cargo.IsValidBountyEntry(hen, henEntry), Is.True);
            Assert.That(cargo.IsValidBountyEntry(rooster, roosterEntry), Is.True);
            Assert.That(cargo.IsValidBountyEntry(hen, roosterEntry), Is.False);
            Assert.That(cargo.IsValidBountyEntry(rooster, henEntry), Is.False);
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(null).Owner, hen);
            Assert.That(cargo.IsValidBountyEntry(hen, henEntry), Is.False);
            server.System<MobStateSystem>().ChangeMobState(rooster, MobState.Dead);
            Assert.That(cargo.IsValidBountyEntry(rooster, roosterEntry), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShipmentsRequireFullQuantitiesAndUnprocessedMaterials()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var cargo = server.System<CargoSystem>();
            void Check(string bounty, string item, int count, string other)
            {
                var entries = server.ProtoMan.Index<CargoBountyPrototype>(bounty).Entries;
                var shipment = new HashSet<EntityUid> { server.EntMan.SpawnAttachedTo(other, map.GridCoords) };
                for (var i = 0; i < count; i++)
                {
                    Assert.That(cargo.IsBountyComplete(shipment, entries, out _), Is.False, bounty);
                    shipment.Add(server.EntMan.SpawnAttachedTo(item, map.GridCoords));
                }
                Assert.That(cargo.IsBountyComplete(shipment, entries, out var matched), Is.True, bounty);
                Assert.That(matched, Has.Count.EqualTo(count));
                Assert.That(shipment, Has.Count.EqualTo(1));
            }

            Check("BountySlimeExtract", "GreySlimeExtract", 5, "FoodEgg");
            Check("BountySalvageRawXenoMeat", "FoodMeatXeno", 10, "FoodMeatXenoCutlet");
            Check("BountySalvageDragon", "FoodMeatDragon", 2, "FoodMeatDragonCooked");
            Check("BountySalvageSpaceBearHide", "MaterialHideBear", 1, "MaterialHideCorgi");
        });
        await pair.CleanReturnAsync();
    }
}
