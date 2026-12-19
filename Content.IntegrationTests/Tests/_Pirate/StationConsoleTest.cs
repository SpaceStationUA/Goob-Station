// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Pirate.Computers.TacticalPlanning;
using Content.Shared._Pirate.Service;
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
            regularPlans.Decks[map.Grid.Owner] = new TacticalPlanDeck();
            Assert.That(enemyPlans.Decks, Is.Empty);

            var console = em.SpawnAttachedTo("ComputerServiceJobBoard", map.GridCoords);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(console, ServiceJobBoardUiKey.Key, user);
            Assert.That(ui.TryGetUiState<ServiceJobBoardConsoleState>(console, ServiceJobBoardUiKey.Key, out var state), Is.True);
            Assert.That(state!.AvailableJobs.Select(id => id.Id), Is.EquivalentTo(new[]
            {
                "ServiceJobTrainingWorkshop", "ServiceJobFeast", "ServiceJobConcert",
                "ServiceJobTalentShow", "ServiceJobEatingContest",
            }));
            Assert.That(state.ActiveJob, Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}
