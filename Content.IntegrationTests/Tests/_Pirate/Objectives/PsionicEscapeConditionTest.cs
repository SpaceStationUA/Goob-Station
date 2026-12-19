// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._DV.Psionics.Components;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Psionics.Glimmer;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Objectives;

[TestFixture]
public sealed class PsionicEscapeConditionTest
{
    [Test]
    public async Task ProgressTracksCurrentGlimmerAndOwnedBodyAndRequiresEscape()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var glimmer = entities.System<GlimmerSystem>();
            var initial = glimmer.Glimmer;
            var map = entities.System<SharedMapSystem>().CreateMap();
            var coords = new EntityCoordinates(map, Vector2.Zero);
            var objective = entities.Spawn("SpyPsionicEscapeObjective", MapCoordinates.Nullspace);
            var body = entities.SpawnAttachedTo("MobHuman", coords);
            var minds = entities.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, body, mind: mind.Comp);

            float? Progress()
            {
                var progress = new ObjectiveGetProgressEvent(mind.Owner, mind.Comp);
                entities.EventBus.RaiseLocalEvent(objective, ref progress);
                return progress.Progress;
            }

            try
            {
                glimmer.SetGlimmer(600, "objective test");
                Assert.That(Progress(), Is.Zero);
                entities.EnsureComponent<PsionicComponent>(body);
                Assert.That(Progress(), Is.EqualTo(0.5f), "Glimmer alone cannot replace evacuation.");
                glimmer.SetGlimmer(150, "objective test");
                Assert.That(Progress(), Is.EqualTo(0.25f));
                minds.TransferTo(mind.Owner, entities.SpawnAttachedTo("MobHuman", coords), mind: mind.Comp);
                Assert.That(Progress(), Is.Zero, "Psionic powers belong to the body.");
            }
            finally
            {
                glimmer.SetGlimmer(initial, "objective test");
                entities.DeleteEntity(objective);
                entities.DeleteEntity(map);
            }
        });
        await pair.CleanReturnAsync();
    }
}
