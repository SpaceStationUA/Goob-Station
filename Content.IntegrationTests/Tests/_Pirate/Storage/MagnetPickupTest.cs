// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage;
using Content.Shared.Storage.Components;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Storage;

[TestFixture]
public sealed class MagnetPickupTest
{
    [Test]
    public async Task ReenabledMagnetPicksUpOnceAndSkipsMissedScans()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var bag = entities.SpawnAtPosition("OreBag", map.GridCoords);
            var ore = entities.SpawnAtPosition("GoldOre1", map.GridCoords);
            var magnet = entities.GetComponent<MagnetPickupComponent>(bag);
            var storage = entities.GetComponent<StorageComponent>(bag);
            var system = server.System<MagnetPickupSystem>();
            var now = server.Timing.CurTime;
            magnet.NextScan = now - TimeSpan.FromMinutes(10);

            system.Update(0f);
            Assert.That(storage.StoredItems, Is.Empty);
            Assert.That(magnet.NextScan, Is.EqualTo(now - TimeSpan.FromMinutes(10)));
            Assert.That(server.System<ItemToggleSystem>().TryActivate(bag), Is.True);
            system.Update(0f);
            Assert.That(storage.StoredItems.ContainsKey(ore), Is.True);
            Assert.That(magnet.NextScan, Is.EqualTo(now + TimeSpan.FromSeconds(1)));

            var second = entities.SpawnAtPosition("DiamondOre1", map.GridCoords);
            system.Update(0f);
            Assert.That(storage.StoredItems.ContainsKey(second), Is.False);

            // An ordinary late tick must not shift the one-second schedule.
            magnet.NextScan = now - TimeSpan.FromMilliseconds(10);
            system.Update(0f);
            Assert.That(storage.StoredItems.ContainsKey(second), Is.True);
            Assert.That(magnet.NextScan, Is.EqualTo(now + TimeSpan.FromMilliseconds(990)));
        });
        await pair.CleanReturnAsync();
    }
}
