// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.StationReportDiscordIntergrationSystem;
using Content.Shared.Paper;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.StationReport;

[TestFixture]
public sealed class StationReportDiscordTest
{
    [Test]
    public async Task OnlyEditedFormsAreSelectedForDiscord()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var report = server.System<StationReportDiscordIntergration>();
            var papers = server.System<PaperSystem>();
            var first = em.SpawnEntity("NanoRepStationReport", map.GridCoords);
            var second = em.SpawnEntity("NanoRepStationReport", map.GridCoords);
            var template = em.GetComponent<PaperComponent>(first).Content;
            Assert.That(template, Is.EqualTo(Loc.GetString("station-report-text")));
            Assert.That(report.FindReportForDiscord(template), Is.Null);

            var edited = template + "!";
            papers.SetContent(second, edited);
            Assert.That(report.FindReportForDiscord(template), Is.EqualTo(edited));
            Assert.That(report.FindReportForDiscord(edited), Is.EqualTo(edited));
            papers.SetContent(second, template);
            Assert.That(report.FindReportForDiscord(template), Is.Null);
        });
        await pair.CleanReturnAsync();
    }
}
