// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Trauma.Projectiles;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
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
    public async Task HitAfterShooterDeletionStillDamagesTheTarget()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var target = em.SpawnEntity("MobHuman", map.GridCoords);
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(target, BodyPartType.Chest).Single().Id;
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Slash"), 5);
            var shooter = em.Spawn(null, MapCoordinates.Nullspace);
            em.DeleteEntity(shooter);

            server.System<DamageableSystem>().ChangeDamage(chest, damage, ignoreResistances: true, origin: shooter, canMiss: false);
            Assert.That(em.GetComponent<DamageableComponent>(target).TotalDamage.Float(), Is.Positive);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PiercingHookOnlyRemainsEmbeddedInItsLastTarget()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var hook = em.SpawnEntity("ChainSickle", map.GridCoords);
            var first = em.SpawnEntity(null, map.GridCoords);
            var second = em.SpawnEntity(null, map.GridCoords);
            void Hit(EntityUid target)
            {
                var hit = new ProjectileHitEvent(new DamageSpecifier(), target);
                em.EventBus.RaiseLocalEvent(hook, ref hit);
            }

            Hit(first);
            var oldContainer = em.GetComponent<EmbeddedContainerComponent>(first);
            Assert.That(oldContainer.EmbeddedObjects, Does.Contain(hook));
            Hit(second);
            Hit(second);
            var current = em.GetComponent<EmbeddedContainerComponent>(second);
            Assert.That(oldContainer.EmbeddedObjects, Is.Empty);
            Assert.That(current.EmbeddedObjects, Is.EquivalentTo(new[] { hook }));
            Assert.That(em.GetComponent<EmbeddableProjectileComponent>(hook).EmbeddedIntoUid, Is.EqualTo(second));
            em.DeleteEntity(hook);
            Assert.That(current.EmbeddedObjects, Is.Empty);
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
