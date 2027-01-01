// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class SpacessonneTest
{
    [Test]
    public async Task FullSetFitsInsideTheBox()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var box = em.SpawnAttachedTo("CarcBoxClassic", map.GridCoords);
            string Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
            EntityUid[] Contents(EntityUid uid) => em.GetComponent<StorageComponent>(uid).Container.ContainedEntities.ToArray();

            var items = Contents(box).ToDictionary(Id);
            Assert.That(items, Has.Count.EqualTo(9));
            Assert.That(items.ContainsKey("BookCarcRulesClassic"), Is.True);
            Assert.That(items.ContainsKey("Paper"), Is.True);
            Assert.That(items.ContainsKey("Pen"), Is.True);
            var tiles = Contents(items["CarcBagClassic"]);
            Assert.That(tiles, Has.Length.EqualTo(72));
            Assert.That(tiles.Count(tile => Id(tile) == "CarcTileStart"), Is.EqualTo(1));
            foreach (var color in new[] { "Red", "Green", "Blue", "Black", "Yellow" })
            {
                var pieces = Contents(items["CarcBagMeeple" + color]);
                Assert.That(pieces, Has.Length.EqualTo(6));
                Assert.That(pieces.Select(Id), Is.All.EqualTo("CarcMeeple" + color));
            }
        });
        await pair.CleanReturnAsync();
    }
}
