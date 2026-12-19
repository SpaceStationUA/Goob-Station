// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Dice;
using Content.Shared.Xenoarchaeology.Artifact;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Science;

[TestFixture]
public sealed class DiceArtifactTest
{
    [TestCase("d20Dice", 5, 15, false, true)]
    [TestCase("d20Dice", 4, 2, false, false)]
    [TestCase("d20Dice", 20, 16, false, false)]
    [TestCase("d20Dice", 20, 2, true, false)]
    [TestCase("d6Dice", 6, 2, false, false)]
    public async Task CheckDiceRoll(string die, int roll, int distance, bool wall, bool triggered)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x <= distance; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            var origin = map.GridCoords.Offset(new Vector2(0.5f));
            var artifact = em.SpawnEntity("TestArtifact", origin);
            var system = server.System<SharedXenoArtifactSystem>();
            system.CreateNode((artifact, em.GetComponent<XenoArtifactComponent>(artifact)), "TriggerDCFive");
            if (wall)
                em.SpawnEntity("WallSolid", origin.Offset(Vector2.UnitX));

            var dice = em.SpawnEntity(die, origin.Offset(new Vector2(distance, 0)));
            server.System<SharedDiceSystem>().SetCurrentValue((dice, em.GetComponent<DiceComponent>(dice)), roll);
            Assert.That(em.HasComponent<XenoArtifactUnlockingComponent>(artifact), Is.False);
            var rolled = new DiceRolledEvent();
            em.EventBus.RaiseLocalEvent(dice, ref rolled);
            Assert.That(em.HasComponent<XenoArtifactUnlockingComponent>(artifact), Is.EqualTo(triggered));
        });
        await pair.CleanReturnAsync();
    }
}
