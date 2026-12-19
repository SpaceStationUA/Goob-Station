// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Medical.WoundPressure;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Systems;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Pulling.Events;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class WoundPressureTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task RequiresAFreeHandAndDoesNotStackOrHeal(bool self)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var pressure = server.System<WoundPressureSystem>();
            var hands = server.System<SharedHandsSystem>();
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var target = self ? user : em.SpawnAttachedTo("MobHuman", map.GridCoords);
            Assert.That(pressure.TryApply(target, user), Is.False, "The patient is not bleeding.");
            Assert.That(server.System<SharedBloodstreamSystem>().TryModifyBleedAmount(target, 4), Is.True);

            var first = em.SpawnAttachedTo("Wrench", map.GridCoords);
            var second = em.SpawnAttachedTo("Wrench", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(user, first), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, second), Is.True);
            Assert.That(pressure.TryApply(target, user), Is.False, "Do not drop held equipment.");
            Assert.That(hands.TryDrop(user, first), Is.True);
            Assert.That(pressure.TryApply(target, user), Is.True);
            Assert.That(pressure.TryApply(target, em.SpawnAttachedTo("MobHuman", map.GridCoords)), Is.False);
            var hand = em.GetComponent<WoundPressureComponent>(target).HandItem;
            Assert.That(hands.IsHolding(user, hand), Is.True);
            var bleed = new BleedModifierEvent(4f, 0.5f);
            em.EventBus.RaiseLocalEvent(target, ref bleed);
            Assert.That(bleed.BleedAmount, Is.EqualTo(2f));
            Assert.That(bleed.BleedReductionAmount, Is.EqualTo(0.5f));

            Assert.That(hands.TryDrop(user, hand), Is.True);
            Assert.That(em.HasComponent<WoundPressureComponent>(target), Is.False);
            bleed = new BleedModifierEvent(4f, 0.5f);
            em.EventBus.RaiseLocalEvent(target, ref bleed);
            Assert.That(bleed.BleedAmount, Is.EqualTo(4f));
            Assert.That(hands.IsHolding(user, second), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task DragAndPressureReleaseIndependently(bool releasePressure)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var patient = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var pulling = server.System<PullingSystem>();
            server.System<SharedBloodstreamSystem>().TryModifyBleedAmount(patient, 4);
            Assert.That(server.System<WoundPressureSystem>().TryApply(patient, user), Is.True);
            var item = em.GetComponent<WoundPressureComponent>(patient).HandItem;
            Assert.That(pulling.TryStartPull(user, patient, force: true), Is.True);
            if (releasePressure)
            {
                Assert.That(server.System<SharedHandsSystem>().TryDrop(user, item), Is.True);
                Assert.That(em.GetComponent<PullerComponent>(user).Pulling, Is.EqualTo(patient));
                Assert.That(em.HasComponent<WoundPressureComponent>(patient), Is.False);
            }
            else
            {
                Assert.That(pulling.TryStopPull(patient, em.GetComponent<PullableComponent>(patient), user), Is.True);
                Assert.That(server.System<SharedHandsSystem>().IsHolding(user, item), Is.True);
                Assert.That(em.HasComponent<WoundPressureComponent>(patient), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SoftCritAllowsShallowBreathingAndAssistanceButNotResistingRescue()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var respiration = server.System<RespiratorSystem>();
            var state = server.System<MobStateSystem>();
            var patient = em.SpawnAttachedTo("MobExperiment", map.GridCoords);
            var rescuer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var lungs = em.GetComponent<RespiratorComponent>(patient);
            var normal = respiration.GetBreathVolume((patient, lungs));
            var internals = server.System<InternalsSystem>();
            var connection = em.GetComponent<InternalsComponent>(patient);
            internals.ConnectBreathTool((patient, connection), em.SpawnAttachedTo("ClothingMaskBreath", map.GridCoords));
            Assert.That(internals.TryConnectTank((patient, connection), em.SpawnAttachedTo("OxygenTankFilled", map.GridCoords)), Is.True);

            state.ChangeMobState(patient, MobState.SoftCritical);
            Assert.That(respiration.GetBreathVolume((patient, lungs)), Is.EqualTo(normal * 0.3f));
            var breath = new InhaleLocationEvent(null, lungs);
            em.EventBus.RaiseLocalEvent(patient, ref breath);
            Assert.That(breath.Gas?.Volume, Is.EqualTo(normal * 0.3f));
            var resist = new AttemptStopPullingEvent(patient);
            em.EventBus.RaiseLocalEvent(patient, ref resist);
            Assert.That(resist.Cancelled, Is.True);
            var release = new AttemptStopPullingEvent(rescuer);
            em.EventBus.RaiseLocalEvent(patient, ref release);
            Assert.That(release.Cancelled, Is.False);
            respiration.AssistBreathing(patient);
            Assert.That(respiration.GetBreathVolume((patient, lungs)), Is.EqualTo(normal));
            breath = new InhaleLocationEvent(null, lungs);
            em.EventBus.RaiseLocalEvent(patient, ref breath);
            Assert.That(breath.Gas?.Volume, Is.EqualTo(normal));
            Assert.That(state.IsSoftCritical(patient), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
