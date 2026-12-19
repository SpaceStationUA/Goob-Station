// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server._Pirate.CrewChoice;
using Content.Server._Pirate.ListeningPost.Components;
using Content.Server._Pirate.ListeningPost.Systems;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.StationEvents.Components;
using Content.Shared._Pirate.CrewChoice;
using Content.Shared.Mind;
using Content.Shared.Players;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.CrewChoice;

[TestFixture]
public sealed class OutpostEnrollmentTest
{
    [Test]
    public async Task LotteryNeedsTwoDistinctVolunteersAndDoesNotPreloadTheGrid()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = em.System<OutpostEnrollmentSystem>();
            var rule = em.Spawn("SyndicateListeningOutpostSpawn", MapCoordinates.Nullspace);
            var evt = em.GetComponent<StationEventComponent>(rule);
            Assert.That(evt.EarliestStart, Is.EqualTo(45));
            Assert.That(evt.MinimumPlayers, Is.EqualTo(25));
            Assert.That(evt.MaxOccurrences, Is.EqualTo(1));
            Assert.That(OutpostEnrollmentSystem.Enrollment, Is.EqualTo(TimeSpan.FromMinutes(1)));
            Assert.That(em.GetComponent<OutpostEnrollmentComponent>(rule).Grid, Is.Null);
            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            Assert.That(selection.AssignmentComplete, "Only selected volunteers may be assigned.");
            Assert.That(selection.Definitions.Single().PickPlayer, Is.False);
            Assert.That(system.DrawTeam(Array.Empty<int>()), Is.Empty);
            Assert.That(system.DrawTeam(new[] { 1, 1 }), Is.Empty);
            Assert.That(system.DrawTeam(new[] { 1, 2 }), Is.EquivalentTo(new[] { 1, 2 }));
            var winners = system.DrawTeam(new[] { 1, 2, 3, 4 });
            Assert.That(winners, Has.Count.EqualTo(2));
            Assert.That(winners, Is.Unique);
            Assert.That(winners, Is.SubsetOf(new[] { 1, 2, 3, 4 }));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TwoSpiesGetSeparateSeatsAndWorkingStationInterception()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = em.System<OutpostEnrollmentSystem>();
            var transform = em.System<SharedTransformSystem>();
            var station = map.GridCoords.EntityId;
            em.EnsureComponent<StationMemberComponent>(station).Station = station;
            var center = transform.GetMapCoordinates(station);
            var rule = em.Spawn("SyndicateListeningOutpostSpawn", MapCoordinates.Nullspace);
            var enrollment = em.GetComponent<OutpostEnrollmentComponent>(rule);
            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            enrollment.Station = station;
            Assert.That(system.LoadOutpost(enrollment, center));
            var grid = enrollment.Grid!.Value;
            var position = transform.GetMapCoordinates(grid);
            Assert.That(position.MapId, Is.EqualTo(center.MapId));
            Assert.That(Vector2.Distance(position.Position, center.Position), Is.InRange(996f, 2004f));
            Assert.That(em.EntityQuery<LongRangeCrewMonitoringServerComponent, TransformComponent>()
                .Count(pair => pair.Item2.GridUid == grid), Is.EqualTo(1));
            Assert.That(em.EntityQuery<LongRangeSurveillanceServerComponent, TransformComponent>()
                .Count(pair => pair.Item2.GridUid == grid), Is.EqualTo(1));
            var source = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var seats = new HashSet<MapCoordinates>();
            for (var i = 0; i < 2; i++)
            {
                var spy = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var location = new AntagSelectLocationEvent(null, (rule, selection), spy);
                em.EventBus.RaiseLocalEvent(rule, ref location);
                var seat = location.Coordinates.Single();
                Assert.That(seats.Add(seat));
                transform.SetMapCoordinates(spy, seat);
                var agent = em.GetComponent<OutpostAgentComponent>(spy);
                Assert.That(system.RecordTransmission((spy, agent), spy), Is.False);
                Assert.That(system.RecordTransmission((spy, agent), source));
                Assert.That(system.RecordTransmission((spy, agent), source), Is.False);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ClosingInvalidAndStaleChoicesDoNotAssignAnything()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true, DummyTicker = false, Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var user = pair.Player!;
            var minds = em.System<SharedMindSystem>();
            var ghost = em.SpawnAtPosition("MobObserver", map.GridCoords);
            minds.TransferTo(user.GetMind()!.Value, ghost, ghostCheckOverride: true);
            var choices = em.System<CrewChoiceSystem>();
            var assigned = 0;
            bool Offer() => choices.Offer(ghost, "Role", "Join the crew?", ["Join"], TimeSpan.FromSeconds(40),
                _ => assigned++);
            Assert.That(Offer());
            Assert.That(Offer(), Is.False);
            var first = choices.GetOffer(ghost)!;
            first.HandleMessage(new SelectCrewChoice(-1));
            first.HandleMessage(new SelectCrewChoice(1));
            first.Close();
            first.HandleMessage(new SelectCrewChoice(0));
            Assert.That(assigned, Is.Zero);
            Assert.That(Offer());
            var second = choices.GetOffer(ghost)!;
            second.HandleMessage(new SelectCrewChoice(0));
            second.HandleMessage(new SelectCrewChoice(0));
            Assert.That(assigned, Is.EqualTo(1));
            Assert.That(Offer());
            var third = choices.GetOffer(ghost)!;
            minds.TransferTo(user.GetMind()!.Value, em.SpawnAtPosition("MobHuman", map.GridCoords),
                ghostCheckOverride: true);
            third.HandleMessage(new SelectCrewChoice(0));
            Assert.That(assigned, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
