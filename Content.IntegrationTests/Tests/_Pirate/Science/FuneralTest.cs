// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Common.Religion;
using Content.IntegrationTests.Pair;
using Content.Server.Mind;
using Content.Server.Storage.EntitySystems;
using Content.Shared._Pirate.Funeral;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Morgue;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Science;

[TestFixture]
public sealed class FuneralTest
{
    [Test]
    public async Task OnlyEmbalmedDepartedPlayersYieldInkCatalyst()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            DummyTicker = false,
            Connected = true,
            Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var body = em.SpawnEntity("MobHuman", map.GridCoords);
            var chaplain = em.SpawnEntity("MobHuman", map.GridCoords);
            var bible = em.SpawnEntity("Bible", map.GridCoords);
            var minds = server.System<MindSystem>();
            var session = server.PlayerMan.Sessions.Single();
            var mind = minds.CreateMind(session.UserId, session.Name);
            minds.TransferTo(mind, body, mind: mind.Comp);
            server.System<MobStateSystem>().ChangeMobState(body, MobState.Dead);
            var solutions = server.System<SharedSolutionContainerSystem>();
            var blood = em.GetComponent<BloodstreamComponent>(body);
            Assert.That(solutions.TryGetSolution(body, blood.BloodSolutionName, out var solution, out _), Is.True);
            solutions.SplitSolution(solution!.Value, 15);
            Assert.That(solutions.TryAddSolution(solution.Value, new Solution("Formaldehyde", 10)), Is.True);

            bool Consecrate()
            {
                em.EventBus.RaiseLocalEvent(bible, new BeforeRangedInteractEvent(chaplain, bible, body, map.GridCoords, true));
                return em.HasComponent<FuneralHolyComponent>(body);
            }

            em.EnsureComponent<BibleUserComponent>(chaplain);
            Assert.That(Consecrate(), Is.False);
            minds.TransferTo(mind, chaplain, mind: mind.Comp);
            Assert.That(Consecrate(), Is.False, "Exactly 10 units is insufficient.");
            Assert.That(solutions.TryAddSolution(solution.Value, new Solution("Formaldehyde", 5)), Is.True);

            em.RemoveComponent<BibleUserComponent>(chaplain);
            Assert.That(Consecrate(), Is.False, "Ordinary crew cannot consecrate the body.");
            em.EnsureComponent<BibleUserComponent>(chaplain);
            Assert.That(Consecrate(), Is.True);
            minds.TransferTo(mind, body, mind: mind.Comp);
            Assert.That(Consecrate(), Is.False, "A returning player invalidates the ritual.");
            minds.TransferTo(mind, chaplain, mind: mind.Comp);
            Assert.That(Consecrate(), Is.True);

            var oven = em.SpawnEntity("Crematorium", map.GridCoords);
            Assert.That(server.System<EntityStorageSystem>().Insert(body, oven), Is.True);
            Assert.That(server.System<SharedCrematoriumSystem>().TryCremate(oven), Is.True);
        });
        await pair.RunTicksSync(350);
        await server.WaitAssertion(() =>
        {
            var found = 0;
            var query = em.EntityQueryEnumerator<MetaDataComponent>();
            while (query.MoveNext(out var uid, out var meta))
            {
                if (meta.EntityPrototype?.ID != "HolyAsh")
                    continue;

                found++;
                Assert.That(server.System<TagSystem>().HasTag(uid, "DemonEssense"), Is.True);
            }
            Assert.That(found, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
