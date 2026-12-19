// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Temperature.Systems;
using Content.Goobstation.Shared.Temperature;
using Content.Shared.Temperature;
using Content.Shared.Temperature.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Temperature;

[TestFixture]
[TestOf(typeof(TemperatureSystem))]
public sealed class TemperatureSystemTest
{
    [Test]
    public async Task ForceChangeTemperatureRaisesOneEvent()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entityManager = server.EntMan;
            var temperatureSystem = server.System<TemperatureSystem>();
            var entity = entityManager.Spawn(null, MapCoordinates.Nullspace);
            var temperature = entityManager.AddComponent<TemperatureComponent>(entity);
            var counter = entityManager.AddComponent<TestTemperatureCounterComponent>(entity);
            var lastTemperature = temperature.CurrentTemperature;
            var requestedTemperature = lastTemperature + 1f;
            var expectedTemperature = requestedTemperature + TemperatureEventCounterSystem.ImmunityAdjustment;

            temperatureSystem.ForceChangeTemperature(entity, requestedTemperature, temperature);

            Assert.Multiple(() =>
            {
                Assert.That(counter.EventCount, Is.EqualTo(1));
                Assert.That(counter.CurrentTemperature, Is.EqualTo(expectedTemperature).Within(0.001f));
                Assert.That(counter.LastTemperature, Is.EqualTo(lastTemperature).Within(0.001f));
                Assert.That(counter.TemperatureDelta, Is.EqualTo(expectedTemperature - lastTemperature).Within(0.001f));
                Assert.That(temperature.CurrentTemperature, Is.EqualTo(expectedTemperature).Within(0.001f));
            });

            counter.CancelNextAttempt = true;
            var temperatureBeforeCancellation = temperature.CurrentTemperature;
            temperatureSystem.ForceChangeTemperature(entity, temperatureBeforeCancellation + 2f, temperature);

            Assert.Multiple(() =>
            {
                Assert.That(temperature.CurrentTemperature, Is.EqualTo(temperatureBeforeCancellation).Within(0.001f));
                Assert.That(counter.EventCount, Is.EqualTo(1));
            });

            entityManager.DeleteEntity(entity);
        });
        await pair.CleanReturnAsync();
    }

    // Only the entity under test participates. Other tests share the server and its systems.
    private sealed class TemperatureEventCounterSystem : EntitySystem
    {
        public const float ImmunityAdjustment = 1f;

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<TestTemperatureCounterComponent, TemperatureImmunityEvent>(OnTemperatureImmunity);
            SubscribeLocalEvent<TestTemperatureCounterComponent, TemperatureChangeAttemptEvent>(OnTemperatureChangeAttempt);
            SubscribeLocalEvent<TestTemperatureCounterComponent, OnTemperatureChangeEvent>(OnTemperatureChange);
        }

        private void OnTemperatureImmunity(Entity<TestTemperatureCounterComponent> _, ref TemperatureImmunityEvent args)
        {
            args.CurrentTemperature += ImmunityAdjustment;
        }

        private void OnTemperatureChangeAttempt(Entity<TestTemperatureCounterComponent> ent, ref TemperatureChangeAttemptEvent args)
        {
            if (!ent.Comp.CancelNextAttempt)
                return;

            ent.Comp.CancelNextAttempt = false;
            args.Cancel();
        }

        private void OnTemperatureChange(Entity<TestTemperatureCounterComponent> ent, ref OnTemperatureChangeEvent args)
        {
            ent.Comp.EventCount++;
            ent.Comp.CurrentTemperature = args.CurrentTemperature;
            ent.Comp.LastTemperature = args.LastTemperature;
            ent.Comp.TemperatureDelta = args.TemperatureDelta;
        }
    }
}

[RegisterComponent]
public sealed partial class TestTemperatureCounterComponent : Component
{
    public int EventCount;
    public float CurrentTemperature;
    public float LastTemperature;
    public float TemperatureDelta;
    public bool CancelNextAttempt;
}
