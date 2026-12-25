// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Power.Components;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Robust.Shared.Maths;
using Content.Shared._Pirate.Computers.TacticalPlanning;
using Content.Shared._Pirate.Service;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Pinpointer;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationConsoleTest
{
    [Test]
    public async Task ConsolesResolveStationAndDoNotShareEnemyPlans()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var peer = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;

            var regular = em.SpawnAttachedTo("TacticalPlanningConsole", map.GridCoords);
            var enemy = em.SpawnAttachedTo("TacticalPlanningConsoleNukeops", map.GridCoords);
            Assert.That(em.GetComponent<StationMapComponent>(regular).TargetGrid, Is.EqualTo(map.Grid.Owner));
            Assert.That(em.HasComponent<NukeopsStationMapComponent>(regular), Is.False);
            Assert.That(em.HasComponent<NukeopsStationMapComponent>(enemy), Is.True);
            var regularPlans = em.GetComponent<TacticalPlanningConsoleComponent>(regular);
            var enemyPlans = em.GetComponent<TacticalPlanningConsoleComponent>(enemy);

            var console = em.SpawnAttachedTo("ComputerServiceJobBoard", map.GridCoords);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var ui = server.System<SharedUserInterfaceSystem>();
            em.RemoveComponent<ApcPowerReceiverComponent>(regular);
            em.RemoveComponent<AccessReaderComponent>(regular);
            var key = TacticalPlanningConsoleUiKey.Key;
            ui.OpenUi(regular, key, user);
            void Request(NetEntity? grid) => em.EventBus.RaiseLocalEvent(regular,
                new TacticalPlanRequestSnapshotMessage(string.Empty, [], grid, 1) { Actor = user, UiKey = key });

            // A client cannot select a foreign grid, nor can a stale request move a drawing to another deck.
            Request(em.GetNetEntity(station));
            Assert.That(regularPlans.Decks, Is.Empty);
            void Dot(string token) => em.EventBus.RaiseLocalEvent(regular,
                new TacticalPlanAddAnnotationMessage(token, TacticalPlanAnnotationKind.Dot, [Vector2.One], Color.Red)
                {
                    Actor = user,
                    UiKey = key,
                });
            var links = em.EnsureComponent<CEZLinkedGridComponent>(map.Grid.Owner);
            links.PeerGrids[1] = peer.Grid.Owner;
            Request(em.GetNetEntity(peer.Grid.Owner));
            var otherDeck = regularPlans.Decks[peer.Grid.Owner];
            links.PeerGrids.Clear();
            Dot(otherDeck.CacheToken);
            Assert.That(otherDeck.Annotations, Is.Empty, "An unlinked grid must stop accepting edits immediately");
            Assert.That(regularPlans.Watching.ContainsKey(user), Is.False);
            ui.CloseUi(regular, key, user);
            ui.OpenUi(regular, key, user);
            Request(null);
            Assert.That(regularPlans.Decks, Contains.Key(map.Grid.Owner));
            var deck = regularPlans.Decks[map.Grid.Owner];
            Dot("stale-deck-token");
            Assert.That(deck.Annotations, Is.Empty);
            Dot(deck.CacheToken);
            Dot(deck.CacheToken);
            Assert.That(deck.Annotations, Has.Count.EqualTo(1), "The second immediate edit bypassed the submission interval");
            Assert.That(enemyPlans.Decks, Is.Empty);
            ui.CloseUi(regular, key, user);
            Assert.That(regularPlans.Watching.ContainsKey(user), Is.False);

            em.GetComponent<ApcPowerReceiverComponent>(console).Powered = true; // No power tick in this fixture.
            var access = server.System<SharedAccessSystem>();
            em.EnsureComponent<AccessComponent>(user);
            Assert.That(access.TrySetTags(user, ["Service"]), Is.True);
            Assert.That(ui.TryOpenUi(console, ServiceJobBoardUiKey.Key, user), Is.True);
            Assert.That(ui.TryGetUiState<ServiceJobBoardConsoleState>(console, ServiceJobBoardUiKey.Key, out var state), Is.True);
            Assert.That(state!.AvailableJobs.Select(id => id.Id), Is.EquivalentTo(new[]
            {
                "ServiceJobTrainingWorkshop", "ServiceJobFeast", "ServiceJobConcert",
                "ServiceJobTalentShow", "ServiceJobEatingContest",
            }));
            Assert.That(state.ActiveJob, Is.Null);

            var second = em.SpawnAttachedTo("ComputerServiceJobBoard", map.GridCoords);
            void Select(int revision) => em.EventBus.RaiseLocalEvent(console,
                new ServiceJobBoardSelectMessage("ServiceJobConcert", revision)
                {
                    Actor = user,
                    UiKey = ServiceJobBoardUiKey.Key,
                });

            // Access can be lost while the console is open. Selection must check it again.
            Assert.That(access.TrySetTags(user, []), Is.True);
            Select(state.Revision);
            Assert.That(ui.TryGetUiState<ServiceJobBoardConsoleState>(console, ServiceJobBoardUiKey.Key, out var denied), Is.True);
            Assert.That(denied!.ActiveJob, Is.Null, "An unauthorized actor cannot start an event");
            Assert.That(access.TrySetTags(user, ["Service"]), Is.True);
            Select(state.Revision);
            Select(state.Revision);
            Assert.That(ui.TryGetUiState<ServiceJobBoardConsoleState>(second, ServiceJobBoardUiKey.Key, out var active), Is.True);
            Assert.That(active!.ActiveJob?.Id, Is.EqualTo("ServiceJobConcert"));
            Assert.That(active.Revision, Is.EqualTo(state.Revision + 1), "A stale selection must not cancel a concert");
            Select(active.Revision);
            Assert.That(ui.TryGetUiState<ServiceJobBoardConsoleState>(second, ServiceJobBoardUiKey.Key, out var cancelled), Is.True);
            Assert.That(cancelled!.ActiveJob, Is.Null);
            Assert.That(cancelled.EndTime, Is.Not.Null, "Cancelling starts the shared cooldown");
        });
        await pair.CleanReturnAsync();
    }
}
