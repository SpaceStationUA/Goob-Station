// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Salvage;
using Content.Shared.Procedural;
using Content.Shared.Salvage.Expeditions;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class ExpeditionDifficultyTest
{
    [Test]
    public async Task MissionsUseEligibleFactions()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var prototypes = server.ResolveDependency<IPrototypeManager>();
            var salvage = server.System<SalvageSystem>();
            foreach (var id in new[] { "Easy", "Moderate", "Hard", "Extreme" })
            {
                var difficulty = prototypes.Index<SalvageDifficultyPrototype>(id);
                for (var seed = 0; seed < 64; seed++)
                {
                    var mission = salvage.GetMission(difficulty, seed);
                    var faction = prototypes.Index<SalvageFactionPrototype>(mission.Faction);
                    Assert.That(faction.AllowedDifficulties?.Contains(id) ?? true, Is.True, $"{id}, seed {seed}");
                    Assert.That(salvage.GetMission(difficulty, seed).Faction, Is.EqualTo(mission.Faction));
                }
            }
        });
        await pair.CleanReturnAsync();
    }
}
