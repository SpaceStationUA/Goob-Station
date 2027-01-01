// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.CCVar;
using Content.Server.Atmos;
using Content.Server.NPC.Pathfinding;
using Content.Server.Power;
using Content.Server.Power.EntitySystems;
using Robust.Server.GameStates;
using Robust.Server.Physics;
using Robust.Shared;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class BloodDefaultsTest
{
    [Test]
    public async Task DefaultServerUsesBlood()
    {
        await using var pair = await PoolManager.GetServerClient();
        var cfg = pair.Server.CfgMan;
        await pair.Server.WaitAssertion(() =>
        {
            Assert.That(cfg.GetCVar(CVars.NetPVS), Is.True);
            Assert.That(cfg.GetCVar(PvsNativeCVars.NetPvsNative), Is.EqualTo(2));
            Assert.That(cfg.GetCVar(PvsNativeCVars.NetPvsNativeWire), Is.True);
            Assert.That(cfg.GetCVar(PhysicsNativeCVars.BroadphaseNative), Is.EqualTo(2));
            Assert.That(cfg.GetCVar(PhysicsNativeCVars.SolverNative), Is.EqualTo(2));
            Assert.That(cfg.GetCVar(AtmosNativeCVars.AtmosNative), Is.EqualTo(2));
            Assert.That(cfg.GetCVar(PowerNativeCVars.PowerNative), Is.EqualTo(2));
            Assert.That(cfg.GetCVar(GoobCVars.DisablePathfinding), Is.False);
            Assert.That(cfg.GetCVar(PathfindingNativeCVars.PathNative), Is.EqualTo(2));
        });

        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("POWER_CORE_LIB")))
        {
            var power = pair.Server.System<PowerNetSystem>();
            var ticks = power.NativeCutoverTicks;
            var fallbacks = power.NativeFallbacks;
            await pair.Server.WaitRunTicks(1);
            Assert.That(power.NativeCutoverTicks, Is.EqualTo(ticks + 1));
            Assert.That(power.NativeFallbacks, Is.EqualTo(fallbacks));
        }

        await pair.CleanReturnAsync();
    }
}
