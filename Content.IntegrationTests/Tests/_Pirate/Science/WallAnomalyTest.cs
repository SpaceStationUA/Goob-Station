// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Atmos.Components;
using Content.Shared.Anomaly;
using Content.Shared.Light.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Science;

[TestFixture]
public sealed class WallAnomalyTest
{
    [TestCase("AnomalyFlesh", "WallMeat")]
    [TestCase("AnomalyIce", "WallIce")]
    [TestCase("AnomalyRockIron", "AsteroidRock")]
    [TestCase("AnomalyShadow", "WallRockChromite")]
    public async Task SeverityChangeConvertsOnlyBareInteriorWalls(string prototype, string material)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var origin = map.GridCoords.Offset(new Vector2(0.5f));
            // The initial stability roll can spawn other effects, so build the room afterwards.
            var anomaly = em.SpawnEntity(prototype, origin);
            for (var x = -1; x <= 7; x++)
            {
                for (var y = -1; y <= 1; y++)
                    maps.SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
            }

            EntityUid Place(string id, int x) => em.SpawnEntity(id, origin.Offset(new Vector2(x, 0)));
            var hull = Place("WallSolid", -1);
            var plain = Place("WallSolid", 1);
            var reinforced = Place("WallReinforced", 2);
            var mounted = Place("WallSolid", 3);
            var device = Place("ApcNetSwitch", 3);
            var distant = Place("WallSolid", 6);

            server.System<SharedAnomalySystem>().ChangeAnomalySeverity(anomaly, -0.1f);

            Assert.That(em.IsQueuedForDeletion(plain), Is.True);
            var replacement = maps.GetAnchoredEntities(map.Grid, new Vector2i(1, 0)).Single(uid => uid != plain);
            Assert.That(em.GetComponent<MetaDataComponent>(replacement).EntityPrototype?.ID, Is.EqualTo(material));
            Assert.That(em.HasComponent<AirtightComponent>(replacement), Is.True);
            Assert.That(em.HasComponent<IsRoofComponent>(replacement), Is.True);
            foreach (var uid in new[] { hull, reinforced, mounted, device, distant })
                Assert.That(em.IsQueuedForDeletion(uid), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
