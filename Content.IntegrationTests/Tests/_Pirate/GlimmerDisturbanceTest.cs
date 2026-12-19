using Content.Server.Psionics.Glimmer;
using Content.Shared._DV.Psionics.Events;
using Content.Shared.Damage;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class GlimmerDisturbanceTest
{
    [Test]
    public async Task DetectorAndNewDisturbanceAccountForTimeBetweenCleanups()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<GlimmerDisturbanceSystem>();
            var detector = server.System<DisturbanceDetectorSystem>();
            var rule = em.SpawnEntity(null, MapCoordinates.Nullspace);
            var source = em.SpawnEntity(null, map.GridCoords);
            system.RegisterAffected(rule, source);
            system.DistributeToAffected(rule, 30);

            // Simulate two half-second gaps without running the cleanup sweep.
            var disturbance = em.GetComponent<GlimmerDisturbanceComponent>(source);
            disturbance.LastUpdate -= TimeSpan.FromSeconds(0.5);
            var reading = detector.GetLevel(map.GridCoords, 20f, 0.04f);
            Assert.That(reading, Is.EqualTo((float) GlimmerDisturbanceSystem.Decay(30, 0.5)));

            disturbance.LastUpdate -= TimeSpan.FromSeconds(0.5);
            system.DistributeToAffected(rule, -5);
            Assert.That(system.TryGetDisturbance(source, out var amount), Is.True);
            Assert.That(amount, Is.EqualTo(GlimmerDisturbanceSystem.Decay(30, 1) - 5).Within(1e-9));
            em.DeleteEntity(source);
            em.DeleteEntity(rule);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NoosphericFryOnlyAffectsWearersOfInsulativeGear()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var ev = new NoosphericFryEvent(new DamageSpecifier(), 0);
            em.EventBus.RaiseLocalEvent(mob, ref ev);
            Assert.That(ev.Affected, Is.False);

            var helmet = em.SpawnAttachedTo("ClothingHeadHelmetInsulated", map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(mob, helmet, "head", silent: true, force: true), Is.True);
            ev = new NoosphericFryEvent(new DamageSpecifier(), 0);
            em.EventBus.RaiseLocalEvent(mob, ref ev);
            Assert.That(ev.Affected, Is.True);
            em.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CancelledDisturbanceDoesNotReachDelayedTargets()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<GlimmerDisturbanceSystem>();
            var rule = em.SpawnEntity(null, MapCoordinates.Nullspace);
            var target = em.SpawnEntity(null, MapCoordinates.Nullspace);

            system.DistributeToAffected(rule, 30);
            system.DistributeToAffected(rule, -30);
            system.RegisterAffected(rule, target);
            Assert.That(system.TryGetDisturbance(target, out _), Is.False);

            system.DistributeToAffected(rule, -5);
            Assert.That(system.TryGetDisturbance(target, out var amount), Is.True);
            Assert.That(amount, Is.EqualTo(-5d));
            em.DeleteEntity(target);
            em.DeleteEntity(rule);
        });

        await pair.CleanReturnAsync();
    }
}
