// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Goobstation.Common.BlockTeleport;
using Content.Pirate.Shared.Hostage;
using Content.Shared._Pirate.Weapons.Misc;
using Content.Shared._Pirate.Weapons.Ranged.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Dynamics.Joints;

namespace Content.IntegrationTests.Tests._Pirate.Security;

[TestFixture]
public sealed class CaptureDeviceTest
{
    [TestCase("MobHuman", 3, false)]
    [TestCase("MobHuman", 4, true)]
    [TestCase("MobHuman", 12, true)]
    [TestCase("MobHuman", 13, false)]
    [TestCase("Pen", 6, false)]
    public async Task OnlyMobsWithinRangeCanBeTethered(string prototype, int meters, bool valid)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var shooter = em.SpawnEntity("MobHuman", map.GridCoords);
            var target = em.SpawnEntity(prototype, map.GridCoords.Offset(new Vector2(meters, 0)));
            var gun = em.SpawnEntity("WeaponGrapplingGunHunter", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(shooter, gun), Is.True);
            var wield = server.System<SharedWieldableSystem>();
            var wieldable = em.GetComponent<WieldableComponent>(gun);
            Assert.That(wield.TryWield(gun, wieldable, shooter), Is.True);

            var ammo = em.GetComponent<BasicEntityAmmoProviderComponent>(gun);
            var grapple = em.GetComponent<GrapplingGunHunterComponent>(gun);
            var take = new TakeAmmoEvent(1, [], map.GridCoords, shooter);
            em.EventBus.RaiseLocalEvent(gun, take);
            Assert.That(ammo.Count, Is.Zero);
            var shot = new GunShotEvent(shooter, take.Ammo);
            em.EventBus.RaiseLocalEvent(gun, ref shot);
            var hook = take.Ammo[0].Entity!.Value;
            Assert.That(grapple.Projectile, Is.EqualTo(hook));
            var embed = new ProjectileEmbedEvent(shooter, gun, target);
            em.EventBus.RaiseLocalEvent(hook, ref embed);

            if (valid)
            {
                Assert.That(grapple.HookedTarget, Is.EqualTo(target));
                Assert.That(em.GetComponent<GrapplingHookedHunterComponent>(target).Gun, Is.EqualTo(gun));
                Assert.That(ammo.Count, Is.Zero);
                var joints = em.GetComponent<JointComponent>(gun).GetJoints;
                var rope = (DistanceJoint) joints[SharedGrapplingGunHunterSystem.GrapplingJoint];
                Assert.That(rope.MaxLength, Is.EqualTo(MathF.Min(meters + grapple.JointSlack, 12f)).Within(0.001f));
                Assert.That(grapple.StopLength, Is.EqualTo(3f));

                // Unequipping and teleporting are independent release paths.
                if (meters == 4)
                    Assert.That(wield.TryUnwield(gun, wieldable, shooter, force: true), Is.True);
                else
                {
                    var teleport = new TeleportAttemptEvent(false);
                    em.EventBus.RaiseLocalEvent(target, ref teleport);
                    Assert.That(teleport.Cancelled, Is.False);
                }

                Assert.That(joints.ContainsKey(SharedGrapplingGunHunterSystem.GrapplingJoint), Is.False);
            }

            // A late embed or the old projectile shutting down must not take the gun out of service.
            em.EventBus.RaiseLocalEvent(hook, ref embed);
            em.DeleteEntity(hook);
            Assert.That(grapple.HookedTarget, Is.Null);
            Assert.That(grapple.Projectile, Is.Null);
            Assert.That(ammo.Count, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NonlethalLauncherCannotBeUsedToExecuteHostages()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var shooter = em.SpawnEntity("MobHuman", map.GridCoords);
            var victim = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0)));
            var gun = em.SpawnEntity("WeaponGrapplingGunHunter", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(shooter, gun), Is.True);
            Assert.That(server.System<SharedHostageSystem>().CanHostage(shooter, victim, gun), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
