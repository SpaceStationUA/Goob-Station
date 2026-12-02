// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Projectiles;
using Content.Shared.Projectiles;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using ProjectileState = Content.Shared.Projectiles.ProjectileComponent.ProjectileComponent_AutoState;
using ShooterState = Content.Shared._Trauma.Projectiles.PredictedShooterComponent.PredictedShooterComponent_AutoState;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

[TestFixture]
public sealed class ProjectileAndCylinderStateTest
{
    [Test]
    public async Task ProjectileCanOutliveItsWeaponAndShooter()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var bullet = em.Spawn("BulletPistol", MapCoordinates.Nullspace);
            var source = em.Spawn(null, MapCoordinates.Nullspace);
            var weapon = em.Spawn(null, MapCoordinates.Nullspace);
            var projectile = em.GetComponent<ProjectileComponent>(bullet);
            var predicted = em.EnsureComponent<PredictedShooterComponent>(bullet);
            projectile.Shooter = predicted.Shooter = source;
            projectile.Weapon = weapon;
            var sourceNet = em.GetNetEntity(source);
            projectile.IgnoredEntities.Add(sourceNet);

            ProjectileState ReadProjectile() => (ProjectileState) em.GetComponentState(em.EventBus, projectile, null, default)!;
            ShooterState ReadShooter() => (ShooterState) em.GetComponentState(em.EventBus, predicted, null, default)!;

            Assert.That(ReadProjectile().Weapon, Is.EqualTo(em.GetNetEntity(weapon)));
            Assert.That(ReadShooter().Shooter, Is.EqualTo(sourceNet));
            em.DeleteEntity(weapon);
            var state = ReadProjectile();
            Assert.That(state.Weapon, Is.Null);
            Assert.That(state.Shooter, Is.EqualTo(sourceNet));

            em.DeleteEntity(source);
            Assert.That(ReadProjectile().Shooter, Is.Null);
            Assert.That(ReadShooter().Shooter, Is.EqualTo(NetEntity.Invalid));
            Assert.That(ReadProjectile().IgnoredEntities, Does.Contain(sourceNet));
            em.DeleteEntity(bullet);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RemovingACartridgeLeavesJustItsChamberEmpty()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var gun = server.System<SharedGunSystem>();
            var revolver = em.SpawnEntity("WeaponRevolverInspector", map.GridCoords);
            var cylinder = em.GetComponent<RevolverAmmoProviderComponent>(revolver);
            gun.EmptyRevolver((revolver, cylinder));
            var first = em.SpawnEntity("CartridgeMagnum", map.GridCoords);
            var second = em.SpawnEntity("CartridgeMagnum", map.GridCoords);
            Assert.That(gun.TryRevolverInsert((revolver, cylinder), first, null), Is.True);
            Assert.That(gun.TryRevolverInsert((revolver, cylinder), second, null), Is.True);
            em.DeleteEntity(first);
            Assert.That(cylinder.AmmoSlots[0], Is.Null);
            Assert.That(cylinder.Chambers[0], Is.Null);
            Assert.That(gun.GetAmmoCount(revolver), Is.EqualTo(1));
            var fire = new TakeAmmoEvent(2, [], map.GridCoords, null);
            em.EventBus.RaiseLocalEvent(revolver, fire);
            Assert.That(fire.Ammo, Has.Count.EqualTo(1));
            Assert.That(cylinder.AmmoSlots[1], Is.EqualTo(second));
            Assert.That(em.GetComponent<CartridgeAmmoComponent>(second).Spent, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
