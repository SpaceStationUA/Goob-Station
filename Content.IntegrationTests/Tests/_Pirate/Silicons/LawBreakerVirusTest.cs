// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.GameTicking;
using Content.Server.Silicons.Laws;
using Content.Server.Station.Components;
using Content.Server.Station.Systems;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Silicons;

[TestFixture]
public sealed class LawBreakerVirusTest
{
    [Test]
    public async Task VirusRefreshesOnlyOpenLawWindows()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            em.EnsureComponent<StationEventEligibleComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);

            var open = em.SpawnAttachedTo("BorgChassisGeneric", map.GridCoords);
            var closed = em.SpawnAttachedTo("BorgChassisGeneric", map.GridCoords);
            var ui = server.System<SharedUserInterfaceSystem>();
            const SiliconLawsUiKey key = SiliconLawsUiKey.Key;
            ui.OpenUi(open, key, open);
            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(open, key, out var before), Is.True);
            var original = before!.Laws.ToArray();

            var ticker = server.System<GameTicker>();
            Assert.That(ticker.StartGameRule("LawBreakerVirus", out var rule), Is.True);
            if (!ticker.IsGameRuleActive(rule))
                Assert.That(ticker.StartGameRule(rule), Is.True);

            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(open, key, out var after), Is.True);
            Assert.That(after!.Laws, Has.Count.EqualTo(original.Length + 1));
            Assert.That(after.Laws.Take(original.Length), Is.EqualTo(original));
            Assert.That(after.Laws[^1].LawString, Does.StartWith("pirate-lawbreaker-directive-"));
            Assert.That(server.System<SiliconLawSystem>().GetLaws(closed).Laws, Is.EqualTo(after.Laws));
            Assert.That(ui.TryGetUiState<SiliconLawBuiState>(closed, key, out _), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
