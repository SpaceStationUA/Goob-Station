// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics.Components;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

public sealed class PiratePelletTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(20, 20)]
    [TestCase(20, 30)]
    [TestCase(40, 20)]
    public async Task EnforcerBuckshotAtThreeTiles(int tickrate, int physicsMinimum)
    {
        // InteractionTest uses a dirty pair per case. Keep the shooter connected for lag compensation.
        await Server.WaitPost(() =>
        {
            Server.CfgMan.SetCVar(PirateVars.DynamicTickrateEnabled, false);
            Server.CfgMan.SetCVar(CVars.NetTickrate, tickrate);
            Server.CfgMan.SetCVar(CVars.TargetMinimumTickrate, physicsMinimum);
        });
        await AddAtmosphere();
        var origin = ToServer(PlayerCoords);
        var aim = origin.Offset(3 * Vector2.UnitX);
        await SetTile(Plating, FromServer(origin.Offset(2 * Vector2.UnitX)), MapData.Grid);
        await SetTile(Plating, FromServer(aim), MapData.Grid);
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
            Assert.That(Vector2.Distance(Transform.GetWorldPosition(SPlayer), center), Is.EqualTo(3f).Within(0.001f));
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
            var report = $"Enforcer {tickrate}/{physicsMinimum}, 3 tiles, 40 m/s, {past}/6 pellets past target, piercing {damage}";
            TestContext.Progress.WriteLine(report);
            Assert.That(damage, Is.Positive, report);
        });
    }
}
