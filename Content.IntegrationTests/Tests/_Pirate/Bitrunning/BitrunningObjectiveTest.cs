// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Fishing.Events;
using Content.Server._Pirate.Bitrunning;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Chemistry.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningObjectiveTest
{
    [Test]
    public async Task CachesRequireTheLocalObjective()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var objectives = server.System<PirateBitrunningObjectiveSystem>();
        var mobs = server.System<MobStateSystem>();
        var transform = server.System<SharedTransformSystem>();
        var maps = server.System<SharedMapSystem>();

        await server.WaitAssertion(() =>
        {
            for (var i = 1; i <= 4; i++)
                maps.SetTile(map.Grid, new Vector2i(i, 0), map.Tile.Tile);

            var center = new EntityCoordinates(map.Grid.Owner, 0.5f, 0.5f);
            var avatar = em.SpawnAttachedTo("MobHuman", center);
            em.EnsureComponent<PirateBitrunningCombatantComponent>(avatar);
            var visitor = em.SpawnAttachedTo("MobHuman", center);

            EntityUid Start(string domain)
            {
                var crate = em.SpawnAttachedTo("PirateLootCrateEncryptedTier1", center);
                Assert.That(objectives.InitializeDomain(domain, map.Grid.Owner, crate), Is.True, domain);
                Assert.That(objectives.CanDeliver(crate), Is.False, domain);
                objectives.ShowObjective(avatar);
                return crate;
            }

            var beach = Start("beach_bar");
            var glass = em.SpawnAttachedTo("DrinkLemonadeGlass", center);
            var sip = new IngestingEvent(glass, new Solution("Lemonade", 5), false);
            em.EventBus.RaiseLocalEvent(visitor, ref sip);
            for (var i = 0; i < 20; i++)
            {
                Assert.That(objectives.CanDeliver(beach), Is.False);
                em.EventBus.RaiseLocalEvent(avatar, ref sip);
            }
            Assert.That(objectives.CanDeliver(beach), Is.True);

            var bay = Start("breeze_bay");
            var caught = new FishCaughtEvent(em.SpawnAttachedTo("FishBass", center));
            em.EventBus.RaiseLocalEvent(visitor, ref caught);
            for (var i = 0; i < 5; i++)
            {
                Assert.That(objectives.CanDeliver(bay), Is.False);
                em.EventBus.RaiseLocalEvent(avatar, ref caught);
            }
            Assert.That(objectives.CanDeliver(bay), Is.True);

            var hunt = Start("grasslands_hunt");
            foreach (var prototype in new[] { "PirateBitrunningReindeerDoe", "PirateBitrunningReindeerBuck", "PirateBitrunningReindeerDoe" })
            {
                Assert.That(objectives.CanDeliver(hunt), Is.False);
                mobs.ChangeMobState(em.SpawnAttachedTo(prototype, center), MobState.Dead);
            }
            Assert.That(objectives.CanDeliver(hunt), Is.True);

            var ritual = Start("heretic_hunt");
            var far = new EntityCoordinates(map.Grid.Owner, 4.5f, 0.5f);
            var objective = em.GetComponent<PirateBitrunningObjectiveComponent>(map.Grid.Owner);
            var rune = em.GetComponent<TransformComponent>(objective.Cache.Owner).Coordinates;
            var points = 0;
            foreach (var (prototype, value) in new[]
                     {
                         ("PirateBitrunningOfficer", 3),
                         ("PirateBitrunningOfficer", 3),
                         ("PirateBitrunningGuard", 2),
                         ("PirateBitrunningCrew", 1),
                         ("PirateBitrunningCrew", 1),
                     })
            {
                var target = em.SpawnAttachedTo(prototype, far);
                mobs.ChangeMobState(target, MobState.Dead);
                Assert.That(mobs.IsDead(target), Is.True, prototype);
                Assert.That(em.GetComponent<PirateBitrunningOfferingComponent>(target).Value, Is.EqualTo(value), prototype);
                Assert.That(objective.Progress, Is.EqualTo(points), prototype);
                Assert.That(objectives.CanDeliver(ritual), Is.False);

                transform.SetCoordinates(target, rune);
                points += value;
                Assert.That(objective.Progress, Is.EqualTo(points), prototype);
            }
            Assert.That(objectives.CanDeliver(ritual), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
