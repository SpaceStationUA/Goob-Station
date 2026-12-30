// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Numerics;
using Content.Goobstation.Common.BlockTeleport;
using Content.Pirate.Shared.Hostage;
using Content.Shared._Pirate.Weapons.Misc;
using Content.Shared._Pirate.Weapons.Ranged.Components;
using Content.Shared.Administration;
using Content.Shared.CombatMode;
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
    [TestCase("MobHuman", 3, null)]
    [TestCase("MobHuman", 4, "unwield")]
    [TestCase("MobHuman", 8, "swapTarget")]
    [TestCase("MobHuman", 8, "swapShooter")]
    [TestCase("MobHuman", 12, "stretch")]
    [TestCase("MobHuman", 13, null)]
    [TestCase("Pen", 6, null)]
    public async Task OnlyMobsWithinRangeCanBeTethered(string prototype, int meters, string? release)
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

            if (release != null)
            {
                Assert.That(grapple.HookedTarget, Is.EqualTo(target));
                Assert.That(em.GetComponent<GrapplingHookedHunterComponent>(target).Gun, Is.EqualTo(gun));
                Assert.That(ammo.Count, Is.Zero);
                var joints = em.GetComponent<JointComponent>(gun).GetJoints;
                var rope = (DistanceJoint) joints[SharedGrapplingGunHunterSystem.GrapplingJoint];
                Assert.That(rope.MaxLength, Is.EqualTo(MathF.Min(meters + grapple.JointSlack, 12f)).Within(0.001f));
                Assert.That(grapple.StopLength, Is.EqualTo(3f));

                // Linking an unpaired teleporter and failed activations also raise these attempts.
                var attempt = new TeleportAttemptEvent(false);
                em.EventBus.RaiseLocalEvent(target, ref attempt);
                em.EventBus.RaiseLocalEvent(shooter, ref attempt);
                Assert.That(grapple.HookedTarget, Is.EqualTo(target));

                var transform = server.System<SharedTransformSystem>();
                var hunter = server.System<SharedGrapplingGunHunterSystem>();
                switch (release)
                {
                    case "unwield":
                        server.System<SharedCombatModeSystem>().SetInCombatMode(shooter, true);
                        grapple.Reeling = true;
                        hunter.Update(0.01f);
                        Assert.That(grapple.Reeling, Is.True);
                        var length = rope.MaxLength;
                        em.AddComponent<AdminFrozenComponent>(shooter);
                        hunter.Update(0.01f);
                        Assert.That(grapple.Reeling, Is.False);
                        Assert.That(rope.MaxLength, Is.EqualTo(length));
                        Assert.That(wield.TryUnwield(gun, wieldable, shooter, force: true), Is.True);
                        break;
                    case "stretch":
                        // Each step is small, but the total span exceeds the fully extended rope.
                        for (var i = 1; i <= 10; i++)
                            transform.SetCoordinates(target, map.GridCoords.Offset(new Vector2(meters + i * 0.03f, 0)));
                        Assert.That(grapple.HookedTarget, Is.EqualTo(target));
                        hunter.Update(0f);
                        break;
                    default:
                        // No attempt event is sent to the second participant in a swap.
                        var other = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(2, 0)));
                        var swapped = release == "swapTarget" ? target : shooter;
                        Assert.That(transform.SwapPositions(other, swapped), Is.True);
                        break;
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
