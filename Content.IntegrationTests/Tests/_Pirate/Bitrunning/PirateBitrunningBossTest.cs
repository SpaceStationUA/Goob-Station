// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Bitrunning;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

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
                if (domain == "colossus")
                {
                    var blast = new BeforeDamageChangedEvent(new DamageSpecifier { DamageDict = { ["Heat"] = 10 } },
                        OriginFlag: DamageableSystem.DamageOriginFlag.Explosion);
                    em.EventBus.RaiseLocalEvent(boss, ref blast);
                    Assert.That(blast.Cancelled, Is.True, "There is no exposed target in the arena.");

                    bool Blocked(int distance)
                    {
                        for (var x = 1; x <= distance; x++)
                            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);
                        var position = new EntityCoordinates(map.Grid.Owner, distance + 0.5f, 0.5f);
                        var shooter = em.SpawnAttachedTo(null, position);
                        em.EnsureComponent<PirateBitrunningCombatantComponent>(shooter);
                        var hit = new BeforeDamageChangedEvent(new DamageSpecifier { DamageDict = { ["Piercing"] = 5 } }, shooter);
                        em.EventBus.RaiseLocalEvent(boss, ref hit);
                        return hit.Cancelled;
                    }

                    Assert.That(Blocked(16), Is.False);
                    Assert.That(Blocked(17), Is.True);
                }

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
