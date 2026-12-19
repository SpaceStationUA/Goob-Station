// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using Content.Server._Pirate.Away;
using Content.Server.GameTicking.Presets;
using Content.Server.Voting;
using Content.Shared._Pirate.Away;
using Content.Shared.Bed.Sleep;
using Content.Shared.SSDIndicator;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class AwayAndVotingTest
{
    [TestCase("Suspicion", 25)]
    [TestCase("GunGame", 20)]
    [TestCase("CaptureTheFlag", 20)]
    public async Task ArenaHintsShowLocalizedGoalsAndActualLimits(string mode, int maximum)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var loc = server.ResolveDependency<ILocalizationManager>();
            var culture = loc.DefaultCulture;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var preset = server.ProtoMan.Index<GamePresetPrototype>(mode);
                var visual = VoteOptionVisuals.ForPreset(preset);
                Assert.That(visual.Hint, Does.Contain(loc.GetString(preset.Description)));
                Assert.That(visual.Hint, Does.Contain($"від 2 до {maximum}"));
                Assert.That(visual.Preview, Is.Null);
            }
            finally
            {
                loc.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(2, false)]
    [TestCase(5, true)]
    [TestCase(10, false)]
    public async Task VoluntaryAbsenceIsTimedSleepWithoutDisconnection(int minutes, bool wakeEarly)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid user = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var away = server.System<AwaySystem>();
            user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            Assert.That(away.TryStart(user, minutes), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            Assert.That(away.TryStart(user, 3), Is.False);
            Assert.That(away.TryStart(user, minutes), Is.True);
            Assert.That(em.HasComponent<AwayComponent>(user), Is.False);
        });
        await pair.RunTicksSync(server.Timing.TickRate * 11);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            Assert.That(em.HasComponent<SleepingComponent>(user), Is.True);
            Assert.That(em.GetComponent<SSDIndicatorComponent>(user).IsSSD, Is.False);
            var state = em.GetComponent<AwayComponent>(user);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            Assert.That((state.Until - now).TotalSeconds, Is.EqualTo(minutes * 60).Within(2));
            if (wakeEarly)
                Assert.That(server.System<SleepingSystem>().TryWaking(user), Is.True);
            else
                state.Until = now;
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            Assert.That(em.HasComponent<AwayComponent>(user), Is.False);
            Assert.That(em.HasComponent<SleepingComponent>(user), Is.False);
            Assert.That(em.GetComponent<SSDIndicatorComponent>(user).IsSSD, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
