// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Body.Components;

namespace Content.IntegrationTests.Tests._Pirate.Science;

[TestFixture]
public sealed class ReagentSlimeTest
{
    [Test]
    public async Task SlimesSpawnWithTheirOwnReagentInsteadOfWater()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            foreach (var reagent in new[] { "Frezon", "Artifexium", "Bruizine" })
            {
                var slime = server.EntMan.SpawnEntity($"ReagentSlime{reagent}", map.GridCoords);
                var solution = server.EntMan.GetComponent<BloodstreamComponent>(slime).BloodReferenceSolution;
                Assert.That(solution.GetTotalPrototypeQuantity(reagent).Float(), Is.EqualTo(100f), reagent);
                Assert.That(solution.GetTotalPrototypeQuantity("Water").Float(), Is.Zero, reagent);
            }
        });

        await pair.CleanReturnAsync();
    }
}
