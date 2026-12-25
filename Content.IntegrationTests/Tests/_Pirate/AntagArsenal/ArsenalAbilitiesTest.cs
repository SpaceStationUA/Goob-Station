// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server.Mind;
using Content.Server.Polymorph.Systems;
using Content.Shared._Goobstation.Weapons.AmmoSelector;
using Content.Shared.Actions;
using Content.Shared.Gravity;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Movement.Components;
using Content.Shared.Power.EntitySystems;
using Content.Shared.StatusEffectNew;
using Content.Shared.Temperature.Components;
using Content.Shared.Trigger.Systems;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.AntagArsenal;

[TestFixture]
public sealed class ArsenalAbilitiesTest
{
    [Test]
    public async Task SpellbookSelectsAllFiveModesAndCosts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var batteries = server.System<SharedBatterySystem>();
        EntityUid book = default;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            book = entities.SpawnAttachedTo("HobbyistSpellBook", map.GridCoords);
            var selector = entities.GetComponent<AmmoSelectorComponent>(book);
            var provider = entities.GetComponent<BatteryAmmoProviderComponent>(book);
            Assert.That(selector.Prototypes, Has.Count.EqualTo(5));
            foreach (var (id, cost) in new[]
            {
                ("ProjectileSparkHobbyist", 250),
                ("ProjectileWehBoltHobbyist", 1000),
                ("ProjectileBananaPeelHobbyist", 500),
                ("ProjectileMagicMissileHobbyist", 166),
                ("ProjectileHealingHobbyist", 333),
            })
            {
                Assert.That(selector.Prototypes.Any(p => p.Id == id), Is.True);
                Assert.That(server.System<SelectableAmmoSystem>().TrySetProto((book, selector), id), Is.True);
                Assert.That(provider.Prototype.Id, Is.EqualTo(id));
                Assert.That(provider.FireCost, Is.EqualTo(cost));
            }
            Assert.That(server.System<SelectableAmmoSystem>().TrySetProto((book, selector), "ProjectileWehBoltHobbyist"), Is.True);
            Assert.That(batteries.TryUseCharge(book, provider.FireCost), Is.True);
            Assert.That(batteries.GetCharge(book), Is.Zero);
        });
        await pair.RunSeconds(4.7f);
        await server.WaitAssertion(() => Assert.That(batteries.GetCharge(book), Is.Zero));
        await pair.RunSeconds(1.6f);
        await server.WaitAssertion(() => Assert.That(batteries.GetCharge(book), Is.EqualTo(1000)));
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task PlushieReturnsMindAndInventoryAndPreventsImmediateRepeat(bool deletePlushie)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var minds = server.System<MindSystem>();
        var inventory = server.System<InventorySystem>();
        EntityUid user = default;
        EntityUid pack = default;
        Entity<MindComponent> mind = default;
        await server.WaitAssertion(() =>
        {
            user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            pack = entities.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            Assert.That(inventory.TryEquip(user, pack, "back", force: true), Is.True);
            mind = minds.CreateMind(null);
            minds.TransferTo(mind, user);
            var projectile = entities.SpawnAttachedTo("ProjectileWehBoltHobbyist", map.GridCoords);
            Assert.That(server.System<TriggerSystem>().Trigger(projectile, user), Is.True);
            entities.DeleteEntity(projectile);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var toy = mind.Comp.CurrentEntity!.Value;
            Assert.That(entities.GetComponent<MetaDataComponent>(toy).EntityPrototype?.ID, Is.EqualTo("PlushieLizard"));
            if (deletePlushie)
                entities.DeleteEntity(toy);
        });
        await pair.RunSeconds(5.5f);
        await server.WaitAssertion(() =>
        {
            Assert.That(minds.TryGetMind(user, out var returned, out _), Is.True);
            Assert.That(returned, Is.EqualTo(mind.Owner));
            Assert.That(inventory.TryGetSlotEntity(user, "back", out var worn) && worn == pack, Is.True);
            Assert.That(server.System<PolymorphSystem>().PolymorphEntity(user, "LizardPlushieMagicMorph"), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task NearbyGuitarsGiveOnlyOneBuffAndWornSkatesKeepTheirOwnModifier()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var status = server.System<StatusEffectsSystem>();
        var inventory = server.System<InventorySystem>();
        EntityUid listener = default;
        EntityUid musician = default;
        EntityUid spectator = default;
        EntityUid distant = default;
        float speed = 0;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            for (var x = 1; x < 8; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 0), map.Tile.Tile);

            EntityUid SpawnAt(int x) => entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(x + 0.5f, 0.5f)));
            EntityUid Guitarist(int x)
            {
                var owner = SpawnAt(x);
                var guitar = entities.SpawnAttachedTo("WeaponShredder", map.GridCoords);
                Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(owner, guitar), Is.True);
                Assert.That(server.System<SharedWieldableSystem>().TryWield(guitar, entities.GetComponent<WieldableComponent>(guitar), owner), Is.True);
                return owner;
            }

            musician = Guitarist(0);
            Guitarist(1);
            listener = SpawnAt(2);
            spectator = SpawnAt(3);
            distant = SpawnAt(7);
            foreach (var user in new[] { listener, distant })
            {
                var headset = entities.SpawnAttachedTo("ClothingMultipleBloodredHeadphones", map.GridCoords);
                Assert.That(inventory.TryEquip(user, headset, "ears", force: true), Is.True);
            }

            var skates = entities.SpawnAttachedTo("ClothingShoesSkatesSyndicate", map.GridCoords);
            Assert.That(inventory.TryEquip(listener, skates, "shoes", force: true), Is.True);
            speed = entities.GetComponent<MovementSpeedModifierComponent>(listener).CurrentSprintSpeed;
            TestContext.Progress.WriteLine($"[arsenal-speed-diagnostic] before: speed={speed:R}, temperature={entities.GetComponent<TemperatureComponent>(listener).CurrentTemperature:R} K");
        });
        await pair.RunSeconds(3.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(status.HasStatusEffect(musician, "StatusEffectShredder"), Is.True);
            Assert.That(status.HasStatusEffect(listener, "StatusEffectShredder"), Is.True);
            Assert.That(status.HasStatusEffect(spectator, "StatusEffectShredder"), Is.False);
            Assert.That(status.HasStatusEffect(distant, "StatusEffectShredder"), Is.False);
            var movement = entities.GetComponent<MovementSpeedModifierComponent>(listener);
            TestContext.Progress.WriteLine($"[arsenal-speed-diagnostic] after: speed={movement.CurrentSprintSpeed:R}, temperature={entities.GetComponent<TemperatureComponent>(listener).CurrentTemperature:R} K, guitar-buff={status.HasStatusEffect(listener, "StatusEffectShredder")}");
            Assert.That(movement.CurrentSprintSpeed, Is.EqualTo(speed * 1.1f).Within(0.001f));
            Assert.That(inventory.TryUnequip(listener, "ears", force: true), Is.True);
        });
        await pair.RunSeconds(5.2f);
        await server.WaitAssertion(() => Assert.That(status.HasStatusEffect(listener, "StatusEffectShredder"), Is.False));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SkatesGrantJumpOnlyWhenWornAndCannotBypassGravityOrClosedDoor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var actions = server.System<SharedActionsSystem>();
        var inventory = server.System<InventorySystem>();
        var transform = server.System<SharedTransformSystem>();
        EntityUid user = default;
        bool CanJump() => actions.GetActions(user).Any(a =>
            entities.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "ActionGravityJump");
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            maps.SetTile(map.Grid, new Vector2i(2, 0), map.Tile.Tile);
            entities.SpawnAttachedTo("Airlock", map.GridCoords.Offset(new Vector2(1.5f, 0.5f)));
            user = entities.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(0.5f, 0.5f)));
            transform.SetLocalRotation(user, Angle.FromWorldVec(Vector2.UnitX));
            var skates = entities.SpawnAttachedTo("ClothingShoesSkatesSyndicate", map.GridCoords);
            Assert.That(inventory.TryEquip(user, skates, "shoes", force: true), Is.True);
            Assert.That(CanJump(), Is.True);

            bool Jump(bool weightless)
            {
                entities.EnsureComponent<MovementIgnoreGravityComponent>(user).Weightless = weightless;
                server.System<SharedGravitySystem>().RefreshWeightless(user);
                var action = new GravityJumpEvent { Performer = user };
                entities.EventBus.RaiseLocalEvent(skates, action);
                return action.Handled;
            }

            Assert.That(Jump(true), Is.False);
            Assert.That(Jump(false), Is.True);
        });
        await pair.RunSeconds(0.8f);
        await server.WaitAssertion(() =>
        {
            Assert.That(transform.GetMapCoordinates(user).Position.X, Is.LessThan(1.5f));
            Assert.That(inventory.TryUnequip(user, "shoes", force: true), Is.True);
            Assert.That(CanJump(), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
