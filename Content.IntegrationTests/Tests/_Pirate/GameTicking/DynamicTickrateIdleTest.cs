// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Reflection;
using Content.Server._Pirate.GameTicking;
using Content.Server.GameTicking;
using Content.Shared._Pirate.CCVars;
using NUnit.Framework;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;
using Robust.UnitTesting.Pool;

namespace Content.IntegrationTests.Tests._Pirate.GameTicking;

[TestFixture]
public sealed class DynamicTickrateIdleTest
{
    private static void Step(DynamicTickrateManager manager, IGameTiming timing)
    {
        // Integration tests leave InSimulation set between frames; the real manager only runs at frame boundaries.
        timing.InSimulation = false;
        manager.BeginTick();
        manager.EndTickBatch();
    }

    [Test]
    public async Task EmptyServerDropsToIdleRateAndSnapsBackOnJoin()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var manager = server.ResolveDependency<DynamicTickrateManager>();
        var timing = server.ResolveDependency<IGameTiming>();
        var ticker = server.ResolveDependency<IEntitySystemManager>().GetEntitySystem<GameTicker>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, true);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMin, 22);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMax, 45);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleRate, 15);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateLobbyRate, 18);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleDelaySeconds, 0);
            server.CfgMan.SetCVar(CVars.NetTickrate, 30);
        });

        await server.WaitPost(() =>
        {
            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(15),
                "An empty server should drop to the configured idle rate.");
        });

        await server.AddDummySession();

        await server.WaitPost(() =>
        {
            Assert.That(server.PlayerMan.PlayerCount, Is.EqualTo(1));
            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(18),
                "A populated lobby should use the configured lobby rate.");
        });

        await server.WaitPost(() =>
        {
            var property = typeof(GameTicker).GetProperty(nameof(GameTicker.RunLevel), BindingFlags.Instance | BindingFlags.Public);
            Assert.That(property, Is.Not.Null);
            property!.GetSetMethod(true)!.Invoke(ticker, new object[] { GameRunLevel.InRound });

            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(22),
                "Starting the round should immediately restore the configured minimum rate.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task IdleRateWaitsForConfiguredDelay()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var manager = server.ResolveDependency<DynamicTickrateManager>();
        var timing = server.ResolveDependency<IGameTiming>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, true);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMin, 20);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMax, 45);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleRate, 15);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateLobbyRate, 20);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleDelaySeconds, 30);
            server.CfgMan.SetCVar(CVars.NetTickrate, 30);
        });

        await server.WaitPost(() =>
        {
            Step(manager, timing);
            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(30),
                "The idle rate must not be applied before the configured delay elapses.");
        });

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleDelaySeconds, 0);
            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(15),
                "An elapsed delay should apply the idle rate immediately.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisabledDynamicTickrateLeavesManualRateAlone()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var manager = server.ResolveDependency<DynamicTickrateManager>();
        var timing = server.ResolveDependency<IGameTiming>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, false);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleRate, 15);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleDelaySeconds, 0);
            server.CfgMan.SetCVar(CVars.NetTickrate, 33);
            Step(manager, timing);
            Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(33),
                "Disabling dynamic tickrate must leave the rate under manual control.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public void ControllerIgnoresSingleStolenWindowAndOnlyDropsAfterSustainedStalls()
    {
        var controller = default(TickrateController);
        var now = TimeSpan.Zero;

        Assert.That(controller.Observe(now, TimeSpan.Zero, 1, 30, 20, 45), Is.EqualTo(30));

        now += TimeSpan.FromSeconds(3);
        Assert.That(controller.Observe(now, TimeSpan.Zero, 0, 30, 20, 45), Is.EqualTo(30),
            "One stolen window must not drop the tick rate.");

        now += TimeSpan.FromSeconds(3);
        Assert.That(controller.Observe(now, TimeSpan.Zero, 90, 30, 20, 45), Is.EqualTo(30));
        now += TimeSpan.FromSeconds(3);
        Assert.That(controller.Observe(now, TimeSpan.Zero, 90, 30, 20, 45), Is.EqualTo(30));

        now += TimeSpan.FromSeconds(3);
        Assert.That(controller.Observe(now, TimeSpan.Zero, 0, 30, 20, 45), Is.EqualTo(30));
        now += TimeSpan.FromSeconds(3);
        Assert.That(controller.Observe(now, TimeSpan.Zero, 0, 30, 20, 45), Is.EqualTo(25),
            "Two consecutive stolen windows should step the rate down once.");
    }

    [Test]
    public async Task PausedEmptyServerWithoutTicksDropsToIdleRate()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var manager = server.ResolveDependency<DynamicTickrateManager>();
        var timing = server.ResolveDependency<IGameTiming>();

        await server.WaitPost(() =>
        {
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, true);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMin, 20);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateMax, 45);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleRate, 15);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateLobbyRate, 20);
            server.CfgMan.SetCVar(PirateVars.DynamicTickrateIdleDelaySeconds, 0);
            server.CfgMan.SetCVar(CVars.NetTickrate, 30);

            timing.Paused = true;
            timing.InSimulation = false;
            try
            {
                // Auto-paused empty servers invoke EndTickBatch without BeginTick.
                manager.EndTickBatch();
                Assert.That(server.CfgMan.GetCVar(CVars.NetTickrate), Is.EqualTo(15),
                    "A paused empty server with zero simulation ticks should still drop to the idle rate.");
            }
            finally
            {
                timing.Paused = false;
            }
        });

        await pair.CleanReturnAsync();
    }
}
