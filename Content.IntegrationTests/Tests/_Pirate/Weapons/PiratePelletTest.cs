// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Server.Physics;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

public sealed class PiratePelletTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(20, 20, false, false)]
    [TestCase(20, 30, false, false)]
    [TestCase(40, 20, false, false)]
    [TestCase(20, 20, false, true)]
    [TestCase(20, 20, true, false)]
    [TestCase(20, 20, true, true)]
    public async Task EnforcerBuckshotAtThreeTiles(int tickrate, int physicsMinimum, bool native, bool wall)
    {
        if (native && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("PHYSICS_CORE_LIB")))
            Assert.Ignore("Requires the native physics library.");

        // InteractionTest uses a dirty pair per case. Keep the shooter connected for lag compensation.
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, false);
            Server.CfgMan.SetCVar(PhysicsNativeCVars.BroadphaseNative, native ? 2 : 0);
            Server.CfgMan.SetCVar(PhysicsNativeCVars.SolverNative, native ? 2 : 0);
            Server.CfgMan.SetCVar(CVars.NetTickrate, tickrate);
            Server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, physicsMinimum);
        });
        await AddAtmosphere();
        var origin = ToServer(PlayerCoords);
        // A missed wall at three tiles would let the pellets hit the mob at four.
        var distance = wall ? 4 : 3;
        var aim = origin.Offset(distance * Vector2.UnitX);
        for (var i = 2; i <= distance; i++)
            await SetTile(Plating, FromServer(origin.Offset(i * Vector2.UnitX)), MapData.Grid);
        var barrier = wall ? ToServer(await Spawn("WallClown", FromServer(origin.Offset(3 * Vector2.UnitX)))) : default;
        var target = ToServer(await Spawn("MobExperiment", FromServer(aim)));
        var gun = ToServer(await PlaceInHands("WeaponShotgunEnforcer"));
        await RunSeconds(2f);
        await UseInHand(); // Wield the Enforcer with its default ShellShotgun ammunition.
        await SetCombatMode(true);

        EntityUid[] pellets = [];
        Vector2 center = default;
        float Piercing() => SEntMan.GetComponent<DamageableComponent>(target)
            .Damage.DamageDict.GetValueOrDefault("Piercing").Float();

        await Server.WaitAssertion(() =>
        {
            Assert.That(STiming.TickRate, Is.EqualTo(tickrate));
            Assert.That(Server.CfgMan.GetCVar(CVars.TargetMinimumTickrate), Is.EqualTo(physicsMinimum));
            center = Transform.GetWorldPosition(target);
            Assert.That(Vector2.Distance(Transform.GetWorldPosition(SPlayer), center), Is.EqualTo(distance).Within(0.001f));
            Assert.That(SEntMan.GetComponent<PhysicsComponent>(target).LinearVelocity.Length(), Is.Zero);
            Assert.That(Piercing(), Is.Zero);
            Assert.That(SGun.AttemptShoot(SPlayer, (gun, SEntMan.GetComponent<GunComponent>(gun)), aim, target), Is.True);
            pellets = SEntMan.EntityQuery<ProjectileComponent>().Where(p => p.Weapon == gun).Select(p => p.Owner).ToArray();
            Assert.That(pellets, Has.Length.EqualTo(6));
            foreach (var pellet in pellets)
                Assert.That(SEntMan.GetComponent<PhysicsComponent>(pellet).LinearVelocity.Length(), Is.EqualTo(40f).Within(0.01f));
        });

        await RunTicks(tickrate / 5); // 0.2 s gives missed pellets time to travel eight tiles.
        await Server.WaitAssertion(() =>
        {
            var past = pellets.Count(p => SEntMan.EntityExists(p) && Transform.GetWorldPosition(p).X > center.X);
            var damage = Piercing();
            var report = $"Enforcer {tickrate}/{physicsMinimum}, {distance} tiles, 40 m/s, {past}/6 pellets past target, piercing {damage}";
            if (wall)
            {
                Assert.That(SEntMan.GetComponent<DamageableComponent>(barrier).TotalDamage.Float(), Is.Positive, report);
                Assert.That(damage, Is.Zero, report);
            }
            else
                Assert.That(damage, Is.Positive, report);
        });
    }
}
