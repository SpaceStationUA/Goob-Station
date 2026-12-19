// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.GPS.Components;
using Content.Pirate.Server.GPS;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class GpsPartnerTest
{
    [Test]
    public async Task RequiresMutualTrackingAndSameMapWithIndependentCooldowns()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var elsewhere = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<GpsPartnerSystem>();
            var containers = server.System<SharedContainerSystem>();
            Entity<GPSComponent> Device(EntityUid wearer)
            {
                var gps = em.SpawnAttachedTo("HandheldGPSBasic", map.GridCoords);
                var bag = em.SpawnAttachedTo(null, map.GridCoords);
                Assert.That(containers.Insert(bag, containers.EnsureContainer<ContainerSlot>(wearer, "test-bag")), Is.True);
                Assert.That(containers.Insert(gps, containers.EnsureContainer<ContainerSlot>(bag, "test-gps")), Is.True);
                var comp = em.GetComponent<GPSComponent>(gps);
                comp.Enabled = true;
                return (gps, comp);
            }

            var miner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var partner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var a = Device(miner);
            var b = Device(partner);
            a.Comp.TrackedEntity = em.GetNetEntity(b.Owner);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            b.Comp.TrackedEntity = em.GetNetEntity(a.Owner);
            b.Comp.Enabled = false;
            Assert.That(system.TrySend(a, miner, false), Is.False);
            b.Comp.Enabled = true;
            Assert.That(system.TrySend(a, partner, false), Is.False);
            var transform = server.System<SharedTransformSystem>();
            transform.SetMapCoordinates(partner, elsewhere.MapCoords);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            transform.SetMapCoordinates(partner, map.MapCoords);
            Assert.That(system.TrySend(a, miner, false), Is.True);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            Assert.That(system.TrySend(a, miner, true), Is.True);
            Assert.That(system.TrySend(a, miner, true), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
