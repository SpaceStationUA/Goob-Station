// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.Emoting.Surrender;
using Content.Pirate.Shared.Hostage;
using Content.Shared._Pirate.Dice;
using Content.Shared._Pirate.Hostage;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Dice;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Item;
using Content.Shared.Lock;
using Content.Shared.Movement.Components;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Security;

[TestFixture]
public sealed class SecurityEquipmentTest
{
    [Test]
    public async Task EvidenceBagSealsTheOriginalItem()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var slots = server.System<ItemSlotsSystem>();
            var box = em.SpawnEntity("BoxEvidenceBag", map.GridCoords);
            Assert.That(em.GetComponent<StorageComponent>(box).StoredItems.Count, Is.EqualTo(5));

            var bag = em.SpawnEntity("EvidenceBag", map.GridCoords);
            var pen = em.SpawnEntity("Pen", map.GridCoords);
            var secondBag = em.SpawnEntity("EvidenceBag", map.GridCoords);
            Assert.That(slots.TryInsert(bag, "slot", secondBag, null), Is.False);
            Assert.That(slots.TryInsert(bag, "slot", pen, null), Is.True);
            Assert.That(server.System<LockSystem>().IsLocked(bag), Is.True);
            Assert.That(em.GetComponent<ItemComponent>(bag).Size, Is.EqualTo(em.GetComponent<ItemComponent>(pen).Size));
            Assert.That(slots.TryEject(bag, "slot", null, out _), Is.False);
            Assert.That(slots.GetItemOrNull(bag, "slot"), Is.EqualTo(pen));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SurrenderShortcutsCaptureButCannotBeCancelledUntilRelease()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var captor = em.SpawnEntity("MobHuman", map.GridCoords);
            var captive = em.SpawnEntity("MobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0f)));
            var gun = em.SpawnEntity("WeaponPistolViper", map.GridCoords);
            var surrender = server.System<SurrenderSystem>();
            var hostages = server.System<SharedHostageSystem>();
            Assert.That(hostages.CanHostage(captor, captive, gun), Is.False);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(captor, gun), Is.True);
            Assert.That(hostages.CanHostage(captor, captor, gun), Is.False);
            Assert.That(surrender.TrySurrender(captive), Is.True);
            var movement = em.GetComponent<MovementSpeedModifierComponent>(captor);
            var originalSpeed = movement.WalkSpeedModifier;
            hostages.TryTakeHostage(captor, captive, gun);
            Assert.That(movement.WalkSpeedModifier, Is.LessThan(originalSpeed));
            Assert.That(em.GetComponent<HostageComponent>(captive).Taker, Is.EqualTo(captor));
            Assert.That(em.GetComponent<HostageTakerComponent>(captor).Weapon, Is.EqualTo(gun));
            surrender.StopSurrendering(captive, false);
            Assert.That(em.HasComponent<SurrenderingComponent>(captive), Is.True);
            em.RemoveComponent<HostageTakerComponent>(captor);
            Assert.That(movement.WalkSpeedModifier, Is.EqualTo(originalSpeed));
            Assert.That(em.HasComponent<HostageComponent>(captive), Is.False);
            surrender.StopSurrendering(captive, false);
            Assert.That(em.HasComponent<SurrenderingComponent>(captive), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FateRequiresAnActualRollWithAUser()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var die = em.SpawnEntity("DiceOfFate", map.GridCoords);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var fate = em.GetComponent<DiceOfFateComponent>(die);
            var dice = server.System<SharedDiceSystem>();
            dice.SetCurrentValue((die, em.GetComponent<DiceComponent>(die)), 10);
            var rolled = new DiceRolledEvent();
            em.EventBus.RaiseLocalEvent(die, ref rolled);
            Assert.That(fate.Used, Is.False);
            rolled.User = user;
            em.EventBus.RaiseLocalEvent(die, ref rolled);
            Assert.That(fate.Used, Is.True);

            // A follow-up landing during the deletion delay cannot grant another reward.
            dice.SetCurrentValue((die, em.GetComponent<DiceComponent>(die)), 11);
            em.EventBus.RaiseLocalEvent(die, ref rolled);
            Assert.That(server.System<SharedHandsSystem>().EnumerateHeld(user), Is.Empty);
        });
        await pair.CleanReturnAsync();
    }
}
