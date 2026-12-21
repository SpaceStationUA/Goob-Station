// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.StatusEffectNew;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class SleepGasTest
{
    [Test]
    public async Task BothTankGasesPreventWakingDuringForcedSleep()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var respiration = server.System<RespiratorSystem>();
            var tanks = server.System<GasTankSystem>();
            var status = server.System<StatusEffectsSystem>();
            var sleeping = server.System<SleepingSystem>();

            EntityUid InhaleFromTank(Gas? mix = null)
            {
                // Compare equal mixtures in identical tanks with the stock medical tank.
                var uid = em.SpawnAttachedTo(mix == null ? "NitrousOxideTankFilled" : "AirTank", map.GridCoords);
                var tank = em.GetComponent<GasTankComponent>(uid);
                if (mix is { } gas)
                {
                    tank.Air.SetMoles(Gas.Oxygen, 1f);
                    tank.Air.SetMoles(gas, 1f);
                }

                var patient = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var volume = respiration.GetBreathVolume((patient, em.GetComponent<RespiratorComponent>(patient)));
                var breath = tanks.RemoveAirVolume((uid, tank), volume);
                Assert.That(respiration.TryInhaleGasToBody(patient, breath), Is.True);
                foreach (var lung in server.System<SharedBodySystem>().GetBodyOrganEntityComps<LungComponent>(patient))
                    em.GetComponent<MetabolizerComponent>(lung.Owner).NextUpdate = TimeSpan.Zero;
                return patient;
            }

            var medical = InhaleFromTank();
            var nitrous = InhaleFromTank(Gas.NitrousOxide);
            var healium = InhaleFromTank(Gas.Healium);
            server.System<MetabolizerSystem>().Update(0f);

            TimeSpan? CheckSleep(EntityUid patient)
            {
                Assert.That(status.TryGetTime(patient, SleepingSystem.StatusEffectForcedSleeping, out var time), Is.True);
                Assert.That(em.HasComponent<SleepingComponent>(patient), Is.True);
                Assert.That(sleeping.TryWakeWithCooldown(patient), Is.False);
                return time.EndEffectTime;
            }

            var stockEnd = CheckSleep(medical);
            var nitrousEnd = CheckSleep(nitrous);
            var healiumEnd = CheckSleep(healium);
            Assert.That(nitrousEnd, Is.GreaterThan(healiumEnd));
            Assert.That(stockEnd, Is.LessThan(healiumEnd));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task InhaledNitrousOxideAndHealiumRespectLungTypeAndDose()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var respiration = server.System<RespiratorSystem>();
            var status = server.System<StatusEffectsSystem>();

            EntityUid Inhale(string mob, Gas gas, float units)
            {
                var target = em.SpawnAttachedTo(mob, map.GridCoords);
                var breath = new GasMixture(Atmospherics.BreathVolume);
                breath.SetMoles(gas, units / Atmospherics.BreathMolesToReagentMultiplier);
                Assert.That(respiration.TryInhaleGasToBody(target, breath), Is.True);
                foreach (var lung in body.GetBodyOrganEntityComps<LungComponent>(target))
                    em.GetComponent<MetabolizerComponent>(lung.Owner).NextUpdate = TimeSpan.Zero;
                return target;
            }

            var light = Inhale("MobHuman", Gas.NitrousOxide, 1);
            var nitrous = Inhale("MobHuman", Gas.NitrousOxide, 3);
            var healium = Inhale("MobHuman", Gas.Healium, 10);
            var hydrakin = Inhale("MobHydrakin", Gas.NitrousOxide, 10);
            server.System<MetabolizerSystem>().Update(0f);

            Assert.That(status.HasStatusEffect(light, SleepingSystem.StatusEffectForcedSleeping), Is.False);
            Assert.That(status.HasStatusEffect(nitrous, SleepingSystem.StatusEffectForcedSleeping), Is.True);
            Assert.That(status.HasStatusEffect(healium, SleepingSystem.StatusEffectForcedSleeping), Is.True);
            Assert.That(status.HasStatusEffect(hydrakin, SleepingSystem.StatusEffectForcedSleeping), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
