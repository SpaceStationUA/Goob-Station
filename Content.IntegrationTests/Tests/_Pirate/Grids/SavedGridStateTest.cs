// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using Content.Goobstation.Shared.ObraDinn;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Timing;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Grids;

[TestFixture]
public sealed class SavedGridStateTest
{
    [Test]
    public async Task LegacyItemTimestampsDoNotBlockUseOrResetValidDelays()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            using var yaml = new StringReader("""
                meta:
                  format: 7
                  category: Entity
                  entityCount: 1
                maps: []
                grids: []
                orphans: [1]
                nullspace: []
                tilemap: {}
                entities:
                - proto: ClothingBeltMilitaryWebbing
                  entities:
                  - uid: 1
                    mapInit: true
                    components:
                    - type: Transform
                      parent: invalid
                    - type: UseDelay
                      delays:
                        default: { length: 1, startTime: 161816, endTime: 161817 }
                        storage: { length: 2, startTime: -1, endTime: 1 }
                """);
            var loader = server.System<MapLoaderSystem>();
            Assert.That(loader.TryLoadEntity(yaml, "saved-belt.yml", out var belt), Is.True);
            var uid = belt!.Value.Owner;
            var delays = server.System<UseDelaySystem>();
            Assert.That(delays.IsDelayed(uid), Is.False);
            Assert.That(delays.TryGetDelayInfo(uid, out var storage, "storage"), Is.True);
            Assert.That(storage!.EndTime, Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(1)));
            Assert.That(delays.TryResetDelay(uid, checkDelayed: true), Is.True);
            Assert.That(delays.IsDelayed(uid), Is.True);
            server.EntMan.DeleteEntity(uid);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DeathSceneCanOutliveItsGrid()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var body = em.GetComponent<ObraDinnBodyComponent>(mob);
            Assert.That(body.Location, Is.Null);

            server.System<MobStateSystem>().ChangeMobState(mob, MobState.Dead);
            Assert.That(body.Location?.NetEntity, Is.EqualTo(em.GetNetEntity(map.Grid.Owner)));
            var space = new EntityCoordinates(map.MapUid, 20, 20);
            server.System<SharedTransformSystem>().SetCoordinates(mob, space);
            var clock = em.GetComponent<ObraDinnClockComponent>(em.SpawnEntity("ObraDinnClock", space));
            clock.Location = body.Location;
            clock.Map = body.Map;
            em.DeleteEntity(map.Grid.Owner);

            Assert.That(em.GetComponentState(em.EventBus, body, null, default), Is.Not.Null);
            Assert.That(em.GetComponentState(em.EventBus, clock, null, default), Is.Not.Null);
            Assert.That(space.TryDistance(em, em.GetCoordinates(clock.Location!.Value), out _), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
