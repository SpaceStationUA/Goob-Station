// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Bitrunning;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class PirateBitrunningBossTest
{
    [Test]
    public async Task OnlyDefeatingTheDomainsBossReleasesItsCache()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        var objectives = server.System<PirateBitrunningObjectiveSystem>();
        var mobs = server.System<MobStateSystem>();
        var thresholds = server.System<MobThresholdSystem>();

        foreach (var (domain, name, tier, health) in new[]
                 {
                     ("ash_drake", "AshDrake", 4, 1250),
                     ("blood_drunk_miner", "BloodDrunkMiner", 4, 650),
                     ("bubblegum", "Bubblegum", 5, 1250),
                     ("colossus", "Colossus", 5, 1250),
                     ("hierophant", "Hierophant", 5, 1250),
                     ("wendigo", "Wendigo", 5, 1250),
                 })
        {
            var map = await pair.CreateTestMap();
            await server.WaitAssertion(() =>
            {
                var center = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
                var boss = em.SpawnAttachedTo($"PirateBitrunningBoss{name}", center);
                var cache = em.SpawnAttachedTo($"PirateLootCrateEncryptedTier{tier}", center);

                Assert.That(objectives.InitializeDomain(domain, map.Grid.Owner, cache), Is.True, domain);
                Assert.That(thresholds.GetThresholdForState(boss, MobState.Dead).Float(), Is.EqualTo(health), domain);
                var other = name == "Wendigo" ? "AshDrake" : "Wendigo";
                mobs.ChangeMobState(em.SpawnAttachedTo($"PirateBitrunningBoss{other}", center), MobState.Dead);
                Assert.That(objectives.CanDeliver(cache), Is.False, domain);

                mobs.ChangeMobState(boss, MobState.Dead);
                Assert.That(objectives.CanDeliver(cache), Is.True, domain);
            });
        }

        await pair.CleanReturnAsync();
    }
}
