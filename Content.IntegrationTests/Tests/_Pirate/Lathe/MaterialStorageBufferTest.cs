// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using Content.Shared.Materials;
using Content.Shared.Materials.OreSilo;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Lathe;

[TestFixture]
public sealed class MaterialStorageBufferTest
{
    [Test]
    public async Task RepeatedReadsIncludeTheSiloWithoutChangingStorage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var storage = server.System<SharedMaterialStorageSystem>();

        await server.WaitAssertion(() =>
        {
            var lathe = entities.SpawnEntity(null, map.GridCoords);
            var silo = entities.SpawnEntity(null, map.GridCoords);
            entities.AddComponent<MaterialStorageComponent>(lathe);
            entities.AddComponent<MaterialStorageComponent>(silo);
            entities.AddComponent<OreSiloComponent>(silo);
            Assert.That(storage.TryChangeMaterialAmount(lathe, "Steel", 100), Is.True);
            Assert.That(storage.TryChangeMaterialAmount(silo, "Steel", 200), Is.True);
            Assert.That(storage.TryChangeMaterialAmount(silo, "Glass", 300), Is.True);

#pragma warning disable RA0002 // Fixture link without transferring the local stock to the silo.
            entities.AddComponent<OreSiloClientComponent>(lathe).Silo = silo;
#pragma warning restore RA0002
            var buffer = new Dictionary<ProtoId<MaterialPrototype>, int>();
            for (var i = 0; i < 2; i++)
            {
                Assert.That(storage.GetStoredMaterials(lathe, buffer: buffer), Is.SameAs(buffer));
                Assert.That(buffer["Steel"], Is.EqualTo(300));
                Assert.That(buffer["Glass"], Is.EqualTo(300));
                buffer.Remove("Steel"); // The UI consumes existing rows while reconciling the list.
            }

            storage.GetStoredMaterials(lathe, localOnly: true, buffer: buffer);
            Assert.That(buffer, Has.Count.EqualTo(1));
            Assert.That(buffer["Steel"], Is.EqualTo(100));
            Assert.That(storage.GetMaterialAmount(silo, "Steel"), Is.EqualTo(200));
            entities.DeleteEntity(silo);
            entities.DeleteEntity(lathe);
        });

        await pair.CleanReturnAsync();
    }
}
