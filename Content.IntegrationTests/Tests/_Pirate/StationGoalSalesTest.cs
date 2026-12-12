// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Server._Pirate.StationGoals;
using Content.Server.Cargo.Systems;
using Content.Shared._Pirate.StationGoals;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationGoalSalesTest
{
    [Test]
    public async Task ConsoleShowsPartialSalesBeforeTheFirstKindIsComplete()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var localization = server.ResolveDependency<ILocalizationManager>();
            var culture = localization.DefaultCulture;
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var em = server.EntMan;
                var station = em.SpawnAttachedTo(null, map.GridCoords);
                em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
                var goals = em.EnsureComponent<StationGoalsComponent>(station);
                Assert.That(server.System<StationGoalSystem>().TryActivate((station, goals), "FoodSupply"), Is.True);

                var console = em.SpawnAttachedTo("ComputerComms", map.GridCoords);
                var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                server.PlayerMan.SetAttachedEntity(pair.Player!, user);
                var ui = server.System<SharedUserInterfaceSystem>();
                ui.OpenUi(console, StationGoalConsoleUiKey.Key, user);

                StationGoalObjectiveState Sell(params string[] items)
                {
                    var sale = new EntitySoldEvent(items.Select(id => em.SpawnAttachedTo(id, map.GridCoords)).ToHashSet(), station);
                    em.EventBus.RaiseEvent(EventSource.Local, ref sale);
                    Assert.That(ui.TryGetUiState<StationGoalConsoleState>(console, StationGoalConsoleUiKey.Key, out var state), Is.True);
                    return state!.Active.Single().Objectives.Single();
                }

                var bread = server.ProtoMan.Index<EntityPrototype>("FoodBreadPlain").Name;
                var first = Sell("FoodBreadPlain", "FoodBakedMuffin");
                Assert.That(first.Current, Is.Zero);
                Assert.That(first.Target, Is.EqualTo(6));
                Assert.That(first.SalesByKind, Has.Count.EqualTo(2));
                Assert.That(first.SalesByKind, Does.Contain((bread, 1, 5)));

                var next = Sell("FoodBreadPlain", "FoodBreadPlain", "FoodBreadPlain", "FoodBreadPlain");
                Assert.That(next.Current, Is.EqualTo(1));
                Assert.That(next.SalesByKind, Does.Contain((bread, 5, 5)));
                Assert.That(first.SalesByKind, Does.Contain((bread, 1, 5)));
            }
            finally
            {
                localization.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
