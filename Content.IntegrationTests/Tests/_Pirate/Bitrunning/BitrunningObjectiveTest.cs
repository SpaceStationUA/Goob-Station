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

        await server.WaitAssertion(() =>
        {
            var avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);
            var visitor = em.SpawnAttachedTo("MobHuman", map.GridCoords);

            EntityUid Start(string domain)
            {
                var crate = em.SpawnAttachedTo("PirateLootCrateEncryptedTier1", map.GridCoords);
                Assert.That(objectives.InitializeDomain(domain, map.Grid.Owner, crate), Is.True, domain);
                Assert.That(objectives.CanDeliver(crate), Is.False, domain);
                objectives.ShowObjective(avatar);
                return crate;
            }

            var beach = Start("beach_bar");
            var glass = em.SpawnAttachedTo("DrinkLemonadeGlass", map.GridCoords);
            var sip = new IngestingEvent(glass, new Solution("Lemonade", 5), false);
            em.EventBus.RaiseLocalEvent(visitor, ref sip);
            for (var i = 0; i < 20; i++)
            {
                Assert.That(objectives.CanDeliver(beach), Is.False);
                em.EventBus.RaiseLocalEvent(avatar, ref sip);
            }
            Assert.That(objectives.CanDeliver(beach), Is.True);

            var bay = Start("breeze_bay");
            var caught = new FishCaughtEvent(em.SpawnAttachedTo("FishBass", map.GridCoords));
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
                mobs.ChangeMobState(em.SpawnAttachedTo(prototype, map.GridCoords), MobState.Dead);
            }
            Assert.That(objectives.CanDeliver(hunt), Is.True);

            var ritual = Start("heretic_hunt");
            var far = new EntityCoordinates(map.Grid.Owner, 4, 0);
            foreach (var prototype in new[] { "PirateBitrunningOfficer", "PirateBitrunningOfficer", "PirateBitrunningGuard", "PirateBitrunningCrew", "PirateBitrunningCrew" })
            {
                var target = em.SpawnAttachedTo(prototype, far);
                mobs.ChangeMobState(target, MobState.Dead);
                Assert.That(objectives.CanDeliver(ritual), Is.False);
                transform.SetCoordinates(target, map.GridCoords);
            }
            Assert.That(objectives.CanDeliver(ritual), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
