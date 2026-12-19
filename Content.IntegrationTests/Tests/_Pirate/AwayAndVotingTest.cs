// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using Content.Server._Pirate.Away;
using Content.Server.Atmos.EntitySystems;
using Content.Server.GameTicking.Presets;
using Content.Server.Voting;
using Content.Shared._Pirate.Away;
using Content.Shared.Atmos;
using Content.Shared.Bed.Sleep;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.SSDIndicator;
using Robust.Shared.Maths;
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

    // The test map defaults to vacuum. Pressure damage could wake the test subject before the assertion.
    private static void FillWithAir(AtmosphereSystem atmos, EntityUid map)
    {
        var moles = new float[Atmospherics.AdjustedNumberOfGases];
        moles[(int) Gas.Oxygen] = 21.824779f;
        moles[(int) Gas.Nitrogen] = 82.10312f;
        atmos.SetMapAtmosphere(map, false, new GasMixture(moles, Atmospherics.T20C));
    }

    [Test]
    public async Task LeavingDuringTheCountdownDoesNotPutAnUnoccupiedBodyToSleep()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid original = default;
        await server.WaitAssertion(() =>
        {
            FillWithAir(server.System<AtmosphereSystem>(), map.MapUid);
            original = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.EntMan.EnsureComponent<NOSSDSleepComponent>(original); // Isolate voluntary sleep from the normal disconnect timer.
            server.PlayerMan.SetAttachedEntity(pair.Player!, original);
            Assert.That(server.System<AwaySystem>().TryStart(original, 5), Is.True);
            server.PlayerMan.SetAttachedEntity(pair.Player!, server.EntMan.SpawnAttachedTo("MobObserver", map.GridCoords));
        });
        await pair.RunSeconds(11);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.EntMan.HasComponent<AwayComponent>(original), Is.False);
            Assert.That(server.EntMan.HasComponent<SleepingComponent>(original), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(2, "timeout")]
    [TestCase(5, "wake")]
    [TestCase(10, "move")]
    [TestCase(5, "delete")]
    public async Task VoluntaryAbsenceIsTimedSleepWithoutDisconnection(int minutes, string finish)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true, Connected = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid user = default;
        TimeSpan start = default;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            FillWithAir(server.System<AtmosphereSystem>(), map.MapUid);
            var away = server.System<AwaySystem>();
            user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            Assert.That(away.TryStart(user, minutes), Is.False);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            Assert.That(away.TryStart(user, 3), Is.False);
            start = server.ResolveDependency<IGameTiming>().CurTime;
            Assert.That(away.TryStart(user, minutes), Is.True);
            Assert.That(em.HasComponent<AwayComponent>(user), Is.False);
        });
        await pair.RunSeconds(11);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            Assert.That(em.HasComponent<SleepingComponent>(user), Is.True);
            Assert.That(em.GetComponent<SSDIndicatorComponent>(user).IsSSD, Is.False);
            var state = em.GetComponent<AwayComponent>(user);
            var now = server.ResolveDependency<IGameTiming>().CurTime;
            // Measure from the start of the server action, not from the later client sync.
            Assert.That((state.Until - start).TotalSeconds, Is.EqualTo(10 + minutes * 60).Within(0.25));
            if (finish == "delete")
                em.DeleteEntity(user);
            else if (finish == "wake")
                Assert.That(server.System<SleepingSystem>().TryWaking(user), Is.True);
            else if (finish == "move")
            {
                var mover = em.GetComponent<InputMoverComponent>(user);
                server.System<SharedMoverController>().SetVelocityDirection((user, mover), Direction.North, 0, true);
            }
            else
                state.Until = now;
        });
        await pair.RunTicksSync(3);
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            if (finish == "delete")
            {
                Assert.That(em.EntityExists(user), Is.False);
                return;
            }

            Assert.That(em.HasComponent<AwayComponent>(user), Is.False);
            Assert.That(em.HasComponent<SleepingComponent>(user), Is.False);
            Assert.That(em.GetComponent<SSDIndicatorComponent>(user).IsSSD, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
