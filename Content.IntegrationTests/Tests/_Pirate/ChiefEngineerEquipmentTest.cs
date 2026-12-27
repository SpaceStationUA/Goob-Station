// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.RCD.Components;
using Content.Shared._Pirate.RCD.Systems;
using Content.Shared._Pirate.Weapons.Ranged.Components;
using Content.Shared._Pirate.Weapons.Ranged.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Projectiles;
using Content.Shared.RCD.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ChiefEngineerEquipmentTest
{
    [Test]
    public async Task CombinedToolKeepsBothRecipeLists()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var tool = em.SpawnEntity("RCDRechargingCE", map.GridCoords);
            var rcd = em.GetComponent<RCDComponent>(em.SpawnEntity("RCD", map.GridCoords));
            var rpd = em.GetComponent<RCDComponent>(em.SpawnEntity("RPD", map.GridCoords));
            var active = em.GetComponent<RCDComponent>(tool);
            var modes = em.GetComponent<RCDModeSwitchComponent>(tool);
            var system = server.System<RCDModeSwitchSystem>();

            Assert.That(active.AvailablePrototypes, Is.EquivalentTo(rcd.AvailablePrototypes));
            Assert.That(system.TrySetMode((tool, modes), 1), Is.True);
            Assert.That(active.IsRpd, Is.True);
            Assert.That(active.AvailablePrototypes, Is.EquivalentTo(rpd.AvailablePrototypes));
            Assert.That(system.TrySetMode((tool, modes), 0), Is.True);
            Assert.That(active.IsRpd, Is.False);
            Assert.That(active.AvailablePrototypes, Is.EquivalentTo(rcd.AvailablePrototypes));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EmitterUsesSeparateAmmoAndOnlyDealsStaminaDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var gun = em.SpawnEntity("WeaponNailgunRecharging", map.GridCoords);
            var modes = em.GetComponent<SwitchableBasicEntityAmmoComponent>(gun);
            var system = server.System<SwitchableBasicEntityAmmoSystem>();
            var guns = server.System<SharedGunSystem>();
            var nails = guns.GetAmmoCount(gun);
            Assert.That(system.TrySetMode((gun, modes), 1), Is.True);
            var charges = guns.GetAmmoCount(gun);
            var take = new TakeAmmoEvent(1, [], map.GridCoords, null);
            em.EventBus.RaiseLocalEvent(gun, take);
            Assert.That(take.Ammo, Has.Count.EqualTo(1));
            var bolt = take.Ammo[0].Entity!.Value;
            Assert.That(em.GetComponent<ProjectileComponent>(bolt).Damage.Empty, Is.True);
            var disabler = em.SpawnEntity("BulletDisabler", map.GridCoords);
            var disablerDamage = em.GetComponent<StaminaDamageOnCollideComponent>(disabler).Damage;
            Assert.That(em.GetComponent<StaminaDamageOnCollideComponent>(bolt).Damage, Is.EqualTo(disablerDamage / 2));
            Assert.That(system.TrySetMode((gun, modes), 0), Is.True);
            Assert.That(guns.GetAmmoCount(gun), Is.EqualTo(nails));
            Assert.That(system.TrySetMode((gun, modes), 1), Is.True);
            Assert.That(guns.GetAmmoCount(gun), Is.EqualTo(charges - 1));
        });
        await pair.CleanReturnAsync();
    }
}
