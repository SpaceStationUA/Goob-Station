// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Numerics;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Trauma.Projectiles;
using Content.Server.NPC.HTN;
using Content.Shared.Damage.Components;
using Content.Shared.Weapons.Hitscan.Events;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

public sealed class FloorGoblinShotTest : InteractionTest
{
    [TestCase("BulletPistol", "Piercing", false)]
    [TestCase("BulletPistol", "Piercing", true)]
    [TestCase("RedLaser", "Heat", true)]
    public async Task ShotsPassThroughCoveredGoblinUntilTileIsRemoved(string ammo, string damageType, bool playerShot)
    {
        var origin = ToServer(TargetCoords);
        var covered = FromServer(origin.Offset(Vector2.UnitX));
        var behind = FromServer(origin.Offset(2 * Vector2.UnitX));
        await SetTile(Floor, TargetCoords, MapData.Grid);
        await SetTile(Floor, covered, MapData.Grid);
        await SetTile(Plating, behind, MapData.Grid);
        var gun = await PlaceInHands(ammo == "RedLaser" ? "WeaponLaserCarbine" : "WeaponPistolMk58");
        var goblin = await SpawnTarget(covered);
        var exposed = await SpawnTarget(behind);

        await Fire();
        await Server.WaitAssertion(() =>
        {
            Assert.That(Damage(goblin), Is.Zero);
            Assert.That(Damage(exposed), Is.Positive, "The shot should continue to the target behind the floor tile.");
        });

        await SetTile(Plating, covered, MapData.Grid);
        await Fire();
        await Server.WaitAssertion(() => Assert.That(Damage(goblin), Is.Positive));

        async Task<NetEntity> SpawnTarget(NetCoordinates coords)
        {
            // A roaming NPC can walk off the tile between the two fixed-direction shots.
            NetEntity target = default;
            await Server.WaitPost(() =>
            {
                var uid = SEntMan.SpawnAtPosition("MobFloorGoblin", ToServer(coords));
                SEntMan.RemoveComponent<HTNComponent>(uid);
                target = SEntMan.GetNetEntity(uid);
            });
            await RunTicks(5);
            return target;
        }

        float Damage(NetEntity mob) =>
            SEntMan.GetComponent<DamageableComponent>(ToServer(mob)).Damage.DamageDict.GetValueOrDefault(damageType).Float();

        async Task Fire()
        {
            await Server.WaitAssertion(() =>
            {
                Assert.That(Transform.GetWorldPosition(ToServer(goblin)),
                    Is.EqualTo(Transform.ToMapCoordinates(ToServer(covered)).Position));
                var shot = SEntMan.SpawnEntity(ammo, origin);
                if (ammo == "RedLaser")
                {
                    var trace = new HitscanTraceEvent
                    {
                        FromCoordinates = origin,
                        ShotDirection = Vector2.UnitX,
                        Gun = ToServer(gun),
                        Shooter = SPlayer,
                        Target = ToServer(goblin),
                    };
                    SEntMan.EventBus.RaiseLocalEvent(shot, ref trace);
                    SEntMan.DeleteEntity(shot);
                    return;
                }

                // A player shot can also hit via the fly-by fixture used for lag compensation.
                SGun.ShootProjectile(shot, Vector2.UnitX, Vector2.Zero, ToServer(gun), playerShot ? SPlayer : null, speed: 10f);
                Assert.That(SEntMan.HasComponent<LagCompProjectileComponent>(shot), Is.EqualTo(playerShot));
            });
            await RunSeconds(0.4f);
        }
    }
}
