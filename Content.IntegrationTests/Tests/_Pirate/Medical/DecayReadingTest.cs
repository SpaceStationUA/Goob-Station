// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Medical;
using Content.Server.Temperature.Systems;
using Content.Shared._Pirate.Traits;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class DecayReadingTest
{
    [Test]
    public async Task ScannerFollowsTemperatureTraitsAndContainer()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var scanner = server.System<HealthAnalyzerSystem>();
            var patient = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var perish = em.GetComponent<PerishableComponent>(patient);
            Assert.That(scanner.GetDecayReading(patient), Is.Null);
            server.System<MobStateSystem>().ChangeMobState(patient, MobState.Dead);
            em.EnsureComponent<CorpseDecayModifierComponent>(patient).Multiplier = 0.75f;
            Assert.That(scanner.GetDecayReading(patient)!.Value.Time, Is.EqualTo(perish.RotAfter / 0.75f));
            var temperature = server.System<TemperatureSystem>();
            temperature.ForceChangeTemperature(patient, 270f);
            Assert.That(scanner.GetDecayReading(patient)!.Value.Paused, Is.True);
            temperature.ForceChangeTemperature(patient, 310f);

            var grave = em.SpawnAttachedTo(null, map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            var multiplier = em.EnsureComponent<ProRottingContainerComponent>(grave).DecayModifier;
            Assert.That(containers.Insert(patient, containers.EnsureContainer<ContainerSlot>(grave, "body")), Is.True);
            Assert.That(scanner.GetDecayReading(patient)!.Value.Time, Is.EqualTo(perish.RotAfter / (0.75f * multiplier)));
            em.EnsureComponent<RottingComponent>(patient);
            Assert.That(scanner.GetDecayReading(patient)!.Value.Started, Is.True);
            em.EnsureComponent<AntiRottingContainerComponent>(grave);
            Assert.That(scanner.GetDecayReading(patient)!.Value.Paused, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
