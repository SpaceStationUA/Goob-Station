// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Salvage.Expeditions;
using Content.Shared.Shuttles.Components;
using Robust.Shared.GameObjects;
using DiskState = Content.Shared.Shuttles.Components.ShuttleDestinationCoordinatesComponent.ShuttleDestinationCoordinatesComponent_AutoState;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ExpeditionDiskTest
{
    [Test]
    public async Task EndingExpeditionsClearsOnlyTheirOwnDisks()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var first = maps.CreateMap(out var firstId);
            var second = maps.CreateMap(out var secondId);
            foreach (var destination in new[] { first, second })
            {
                em.AddComponent<FTLDestinationComponent>(destination);
                em.AddComponent<SalvageExpeditionComponent>(destination);
            }

            EntityUid Disk(EntityUid destination)
            {
                var uid = em.SpawnEntity("CoordinatesDisk", map.GridCoords);
                var disk = em.GetComponent<ShuttleDestinationCoordinatesComponent>(uid);
                disk.Destination = destination;
                em.Dirty(uid, disk);
                return uid;
            }

            void CheckDisk(EntityUid uid, EntityUid? expected)
            {
                var disk = em.GetComponent<ShuttleDestinationCoordinatesComponent>(uid);
                Assert.That(disk.Destination, Is.EqualTo(expected));
                var state = (DiskState) em.GetComponentState(em.EventBus, disk, null, default)!;
                Assert.That(state.Destination, Is.EqualTo(em.GetNetEntity(expected)));
            }

            var a = Disk(first);
            var b = Disk(second);
            var copy = Disk(first);
            maps.DeleteMap(firstId);
            CheckDisk(a, null);
            CheckDisk(b, second);
            CheckDisk(copy, null);

            maps.DeleteMap(secondId);
            CheckDisk(b, null);
            em.DeleteEntity(a);
            em.DeleteEntity(b);
            em.DeleteEntity(copy);
        });
        await pair.CleanReturnAsync();
    }
}
