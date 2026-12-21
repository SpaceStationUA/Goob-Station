// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.EntitySystems;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Inventory;
using Content.Shared.StatusEffectNew;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class SleepGasTest
{
    [Test]
    public async Task BothTankGasesPreventWakingDuringForcedSleep()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid medical = default, nitrous = default, healium = default;
        await server.WaitAssertion(() =>
        {
            server.System<SharedMapSystem>().CreateMap(out var mapId);
            var path = new ResPath("Maps/Test/Breathing/3by3-20oxy-80nit.yml");
            Assert.That(server.System<MapLoaderSystem>().TryLoadGrid(mapId, path, out var grid), Is.True);
            var coords = new EntityCoordinates(grid!.Value.Owner, 0.5f, 0.5f);
            var tanks = server.System<GasTankSystem>();
            var inventory = server.System<InventorySystem>();

            EntityUid ConnectTank(Gas? mix = null)
            {
                // Compare equal mixtures in identical tanks with the stock medical tank.
                var uid = em.SpawnAttachedTo(mix == null ? "NitrousOxideTankFilled" : "AirTank", coords);
                var tank = em.GetComponent<GasTankComponent>(uid);
                if (mix is { } gas)
                {
                    tank.Air.SetMoles(Gas.Oxygen, 1f);
                    tank.Air.SetMoles(gas, 1f);
                }

                var patient = em.SpawnAttachedTo("MobHuman", coords);
                var mask = em.SpawnAttachedTo("ClothingMaskBreath", coords);
                Assert.That(inventory.TryEquip(patient, mask, "mask", force: true), Is.True);
                Assert.That(inventory.TryEquip(patient, uid, "back", force: true), Is.True);
                Assert.That(tanks.ConnectToInternals((uid, tank), patient), Is.True);
                return patient;
            }

            medical = ConnectTank();
            nitrous = ConnectTank(Gas.NitrousOxide);
            healium = ConnectTank(Gas.Healium);
        });

        TimeSpan? CheckSleep(EntityUid patient)
        {
            var status = server.System<StatusEffectsSystem>();
            Assert.That(status.TryGetTime(patient, SleepingSystem.StatusEffectForcedSleeping, out var time), Is.True);
            Assert.That(em.HasComponent<SleepingComponent>(patient), Is.True);
            Assert.That(server.System<SleepingSystem>().TryWakeWithCooldown(patient), Is.False);
            return time.EndEffectTime;
        }

        // First inhalation at 2 s, processed by the lungs at 3 s. Breathing repeats every 4 s.
        TimeSpan? stockEnd = null, nitrousEnd = null, healiumEnd = null;
        await pair.RunSeconds(3.5f);
        await server.WaitAssertion(() =>
        {
            stockEnd = CheckSleep(medical);
            nitrousEnd = CheckSleep(nitrous);
            healiumEnd = CheckSleep(healium);
            Assert.That(nitrousEnd, Is.GreaterThan(healiumEnd));
            Assert.That(stockEnd, Is.LessThan(healiumEnd));
        });

        await pair.RunSeconds(4f);
        await server.WaitAssertion(() =>
        {
            Assert.That(CheckSleep(medical), Is.GreaterThan(stockEnd));
            Assert.That(CheckSleep(nitrous), Is.GreaterThan(nitrousEnd));
            Assert.That(CheckSleep(healium), Is.GreaterThan(healiumEnd));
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
