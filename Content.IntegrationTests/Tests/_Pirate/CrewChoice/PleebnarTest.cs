// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Server._Pirate.CrewChoice;
using Content.Server.Ghost.Roles.Components;
using Content.Shared.Actions.Components;
using Content.Shared.Mind;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.CrewChoice;

[TestFixture]
public sealed class PleebnarTest
{
    [Test]
    public async Task GhostCanOnlySelectKnownVisionsAndReachNearbyMinds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var map = em.System<SharedMapSystem>().CreateMap();
            var pleebnar = em.SpawnAttachedTo("MobPleebnar", new EntityCoordinates(map, Vector2.Zero));
            // SharedTransformSystem.InRange uses strict distance < range on the same grid.
            var recipient = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(map, new Vector2(14.99f, 0)));
            var boundary = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(map, new Vector2(15, 0)));
            var distant = em.SpawnAttachedTo("MobHuman", new EntityCoordinates(map, new Vector2(15.1f, 0)));
            var system = em.System<PleebnarSystem>();
            var comp = em.GetComponent<PleebnarComponent>(pleebnar);
            Assert.That(em.HasComponent<GhostTakeoverAvailableComponent>(pleebnar));
            system.SelectVision((pleebnar, comp), -1);
            Assert.That(comp.Vision, Is.Null);
            system.SelectVision((pleebnar, comp), 0);
            system.SelectVision((pleebnar, comp), int.MaxValue);
            Assert.That(comp.Vision, Is.EqualTo("pleebnar-flowers"));
            Assert.That(system.CanReceive(pleebnar, recipient), Is.False);
            var minds = em.System<SharedMindSystem>();
            foreach (var target in new[] { pleebnar, recipient, boundary, distant })
            {
                var mind = minds.CreateMind(null);
                minds.TransferTo(mind.Owner, target, mind: mind.Comp);
            }
            Assert.That(system.CanReceive(pleebnar, pleebnar), Is.False);
            Assert.That(system.CanReceive(pleebnar, recipient));
            Assert.That(system.CanReceive(pleebnar, boundary), Is.False);
            Assert.That(system.CanReceive(pleebnar, distant), Is.False);
            var action = em.Spawn("ActionPleebnarTelepathy", MapCoordinates.Nullspace);
            Assert.That(em.GetComponent<ActionComponent>(action).UseDelay, Is.EqualTo(TimeSpan.FromSeconds(30)));
            Assert.That(em.GetComponent<TargetActionComponent>(action).Range, Is.EqualTo(15));
        });
        await pair.CleanReturnAsync();
    }
}
