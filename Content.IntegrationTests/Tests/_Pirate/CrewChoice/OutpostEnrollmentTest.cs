// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Pirate.Server.SecretTP.Components;
using Content.Server._Pirate.Antag;
using Content.Server._Pirate.CrewChoice;
using Content.Server._Pirate.ListeningPost.Components;
using Content.Server._Pirate.ListeningPost.Systems;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.Decals;
using Content.Server.StationEvents.Components;
using Content.Shared._Pirate.CrewChoice;
using Content.Shared.GameTicking.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Players;
using Content.Shared.Roles;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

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
            Assert.That(OutpostEnrollmentSystem.FillTeam(Array.Empty<int>(), _ => true), Is.Empty);
            Assert.That(OutpostEnrollmentSystem.FillTeam(new[] { 1, 1 }, _ => true), Is.Empty);
            Assert.That(OutpostEnrollmentSystem.FillTeam(new[] { 1, 2 }, _ => true), Is.EquivalentTo(new[] { 1, 2 }));
            var winners = OutpostEnrollmentSystem.FillTeam(new[] { 1, 2, 3, 4 }, id => id != 2);
            Assert.That(winners, Has.Count.EqualTo(2));
            Assert.That(winners, Is.Unique);
            Assert.That(winners, Is.EqualTo(new[] { 1, 3 }), "The third volunteer replaces the failed spawn.");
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
            // GetDecalsInRange only searches the origin chunk. Both markings are in negative X chunks.
            var decals = em.System<DecalSystem>().GetDecalsIntersecting(grid, new Box2(-32, -32, 32, 32));
            Assert.That(decals.Any(d => d.Decal.Id == "syndlogo1"));
            Assert.That(decals.Any(d => d.Decal.Id == "Delivery"));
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
    public async Task SecretBudgetMustCoverBothAgentsBeforeLoadingThePost()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true, InLobby = true, Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, body, mind: mind.Comp);
            em.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");

            var rule = em.Spawn("SyndicateListeningOutpostSpawn", MapCoordinates.Nullspace);
            var def = em.GetComponent<AntagSelectionComponent>(rule).Definitions.Single();
            var scheduler = em.Spawn("SecretTP", MapCoordinates.Nullspace);
            var budget = em.GetComponent<SecretTPComponent>(scheduler);
            em.EnsureComponent<ActiveGameRuleComponent>(scheduler);
            Assert.That(budget.AntagPoints["SyndicateSpy"], Is.EqualTo(1));
            budget.JobPoints["Passenger"] = 1;
            var single = new PirateAntagAssignmentAttemptEvent(rule, pair.Player!, def);
            em.EventBus.RaiseLocalEvent(rule, ref single, true);
            Assert.That(single.Cancelled, Is.False);
            var team = new PirateAntagAssignmentAttemptEvent(rule, pair.Player!, def, RequiredSlots: 2);
            em.EventBus.RaiseLocalEvent(rule, ref team, true);
            Assert.That(team.Cancelled);
            budget.JobPoints["Passenger"] = 2;
            team = new PirateAntagAssignmentAttemptEvent(rule, pair.Player!, def, RequiredSlots: 2);
            em.EventBus.RaiseLocalEvent(rule, ref team, true);
            Assert.That(team.Cancelled, Is.False);
            Assert.That(em.GetComponent<OutpostEnrollmentComponent>(rule).Grid, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LostSecondVolunteerRestoresTheFirstToTheirOriginalMind()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            // Do not auto-spawn the dummy session. It has no database login.
            Connected = true, InLobby = true, DummyTicker = false, Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var second = await server.AddDummySession("OutpostReserve");
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var first = pair.Player!;
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(first.UserId, first.Name).Owner;
            var ghost = em.SpawnAtPosition("MobObserver", map.GridCoords);
            minds.TransferTo(mind, ghost, ghostCheckOverride: true);
            var rule = em.Spawn("SyndicateListeningOutpostSpawn", MapCoordinates.Nullspace);
            var enrollment = em.GetComponent<OutpostEnrollmentComponent>(rule);
            enrollment.Station = enrollment.Grid = map.GridCoords.EntityId;
            enrollment.Seats.Add(em.SpawnAttachedTo("SpawnPointSyndicateSpy", map.GridCoords));
            enrollment.Enrolled.Add(first, ghost);
            // A second volunteer no longer controls the enrolled observer.
            enrollment.Enrolled.Add(second, em.SpawnAtPosition("MobObserver", map.GridCoords));
            var team = em.System<OutpostEnrollmentSystem>().AssignTeam(rule, enrollment, [first, second]);
            Assert.That(team, Is.Empty);
            Assert.That(enrollment.Seats, Is.Empty, "The first member really did spawn before rollback.");
            Assert.That(first.GetMind(), Is.EqualTo(mind));
            Assert.That(first.AttachedEntity, Is.Not.EqualTo(ghost));
            Assert.That(em.HasComponent<GhostComponent>(first.AttachedEntity!.Value));
            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            Assert.That(selection.AssignedMinds, Is.Empty);
            Assert.That(selection.AssignedSessions, Is.Empty);
            Assert.That(selection.PreSelectedSessions, Is.Empty);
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
