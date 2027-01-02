// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Body.Components;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class BodyUpdateTimersTest
{
    [Test]
    public async Task PausedBodiesAndOrgansKeepTheirTimersUntilResumed()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var metadata = server.System<MetaDataSystem>();
        EntityUid human = default;
        EntityUid lung = default;
        EntityUid brain = default;
        EntityUid stomach = default;

        TimeSpan[] Timers() =>
        [
            em.GetComponent<RespiratorComponent>(human).NextUpdate,
            em.GetComponent<ThermalRegulatorComponent>(human).NextUpdate,
            em.GetComponent<BloodstreamComponent>(human).NextUpdate,
            em.GetComponent<MetabolizerComponent>(lung).NextUpdate,
            em.GetComponent<NerveSystemComponent>(brain).NextUpdate,
            em.GetComponent<StomachComponent>(stomach).NextUpdate,
        ];

        void Pause(bool paused)
        {
            metadata.SetEntityPaused(human, paused);
            metadata.SetEntityPaused(lung, paused);
            metadata.SetEntityPaused(brain, paused);
            metadata.SetEntityPaused(stomach, paused);
        }

        await server.WaitAssertion(() =>
        {
            var body = server.System<SharedBodySystem>();
            human = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            lung = body.GetBodyOrganEntityComps<LungComponent>(human).Single().Owner;
            brain = body.GetBodyOrganEntityComps<NerveSystemComponent>(human).Single().Owner;
            stomach = body.GetBodyOrganEntityComps<StomachComponent>(human).Single().Owner;
        });

        // Let post-map-init scheduling finish before taking the baseline.
        await server.WaitRunTicks(2);
        TimeSpan[] before = [];
        await server.WaitAssertion(() =>
        {
            Pause(true);
            em.GetComponent<BodyComponent>(human).HealAt = TimeSpan.Zero;
            before = Timers();
        });

        await server.WaitRunTicks(3 * server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            Assert.That(Timers(), Is.EqualTo(before));
            Assert.That(em.GetComponent<BodyComponent>(human).HealAt, Is.EqualTo(TimeSpan.Zero));
            Pause(false);
            before = Timers();
        });

        await server.WaitRunTicks(4 * server.Timing.TickRate);
        await server.WaitAssertion(() =>
        {
            var after = Timers();
            for (var i = 0; i < after.Length; i++)
                Assert.That(after[i], Is.GreaterThan(before[i]), $"Timer {i} did not advance after resume.");
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PassiveDamageWaitsForAnUnpausedEntity()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var metadata = server.System<MetaDataSystem>();
            var system = server.System<PassiveDamageSystem>();
            var uid = server.EntMan.SpawnAttachedTo("MobShadowkin", map.GridCoords);
            var passive = server.EntMan.GetComponent<PassiveDamageComponent>(uid);
            passive.NextDamage = TimeSpan.Zero;

            metadata.SetEntityPaused(uid, true);
            system.Update(0f);
            Assert.That(passive.NextDamage, Is.EqualTo(TimeSpan.Zero));

            metadata.SetEntityPaused(uid, false);
            system.Update(0f);
            Assert.That(passive.NextDamage, Is.EqualTo(server.Timing.CurTime + TimeSpan.FromSeconds(passive.Interval)));
        });
        await pair.CleanReturnAsync();
    }
}
