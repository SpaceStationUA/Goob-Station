// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Goobstation.Common.MartialArts;
using Content.Goobstation.Shared.MartialArts.Components;
using Content.Pirate.Shared.AntagArsenal;
using Content.Shared.Actions;
using Content.Shared.Body.Components;
using Content.Shared.Charges.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Damage;
using Content.Shared.FixedPoint;
using Content.Shared.Foldable;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Movement.Pulling.Components;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.Projectiles;
using Content.Shared.StatusEffectNew;
using Content.Shared.Stunnable;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.AntagArsenal;

[TestFixture]
public sealed class ArsenalCombatTest
{
    [Test]
    public async Task BulletCatcherNeedsAHandAndOnlyPaysForThreeEligibleShots()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var item = entities.SpawnAttachedTo("BulletCatcher", map.GridCoords);
            var hands = server.System<SharedHandsSystem>();
            var charges = server.System<SharedChargesSystem>();
            bool Fire(ReflectType type)
            {
                var shot = new HitScanReflectAttemptEvent(null, user, type, Vector2.UnitX, false, null);
                entities.EventBus.RaiseLocalEvent(user, ref shot);
                return shot.Reflected;
            }

            Assert.That(hands.TryPickupAnyHand(user, item), Is.True);
            Assert.That(Fire(ReflectType.Energy), Is.False);
            Assert.That(Fire(ReflectType.Magic), Is.False);
            Assert.That(charges.GetCurrentCharges(item), Is.EqualTo(3));
            var bullet = entities.SpawnAttachedTo("BulletPistol", map.GridCoords);
            var hit = new ProjectileReflectAttemptEvent(bullet, entities.GetComponent<ProjectileComponent>(bullet), false);
            entities.EventBus.RaiseLocalEvent(user, ref hit);
            Assert.That(hit.Cancelled, Is.True);
            Assert.That(charges.GetCurrentCharges(item), Is.EqualTo(2));

            var bag = entities.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(user, bag, "back", force: true), Is.True);
            Assert.That(server.System<SharedStorageSystem>().Insert(bag, item, out _), Is.True);
            Assert.That(Fire(ReflectType.NonEnergy), Is.False);
            Assert.That(charges.GetCurrentCharges(item), Is.EqualTo(2));
            Assert.That(hands.TryPickupAnyHand(user, item), Is.True);
            Assert.That(Fire(ReflectType.NonEnergy), Is.True);
            Assert.That(Fire(ReflectType.NonEnergy), Is.True);
            Assert.That(Fire(ReflectType.NonEnergy), Is.False);
            Assert.That(charges.IsEmpty(item), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FoldedChairsDeliverOnlyTheirOwnTwoDoses()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var solutions = server.System<SharedSolutionContainerSystem>();
            foreach (var (id, reagent) in new[] { ("ChairToadySpawnFolded", "JuiceThatMakesYouWeh"), ("ChairHewSpawnFolded", "JuiceThatMakesYouHew") })
            {
                var chair = entities.SpawnAttachedTo(id, map.GridCoords);
                Assert.That(entities.GetComponent<FoldableComponent>(chair).IsFolded, Is.True);
                Assert.That(solutions.TryGetSolution(chair, "melee", out _, out var reservoir), Is.True);
                Assert.That(reservoir!.Contents.Single().Reagent.Prototype, Is.EqualTo(reagent));
                foreach (var species in new[] { "MobHuman", "MobReptilian" })
                {
                    var target = entities.SpawnAttachedTo(species, map.GridCoords);
                    var hit = new MeleeHitEvent([target], user, chair, new DamageSpecifier(), null, map.GridCoords);
                    entities.EventBus.RaiseLocalEvent(chair, hit);
                    Assert.That(solutions.TryGetSolution(target, BloodstreamComponent.DefaultBloodSolutionName, out _, out var blood), Is.True);
                    Assert.That(blood!.GetReagentQuantity(new ReagentId(reagent, null)), Is.EqualTo(FixedPoint2.New(5)), species);
                }
                Assert.That(reservoir.Volume, Is.EqualTo(FixedPoint2.Zero));
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BeltGrantsSevenMovesAndOneChairThenRevokesOnlyItsOwnStyle()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var belt = entities.SpawnAttachedTo("ClothingBeltIntercontinentalChampion", map.GridCoords);
            var inventory = server.System<InventorySystem>();
            var hands = server.System<SharedHandsSystem>();
            var actions = server.System<SharedActionsSystem>();
            bool HasChairAction() => actions.GetActions(user).Any(a =>
                entities.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "ActionSummonSteelChair");
            bool Summon()
            {
                var summon = new SummonSteelChairActionEvent { Performer = user };
                entities.EventBus.RaiseLocalEvent(belt, summon);
                return summon.Handled;
            }

            Assert.That(inventory.TryEquip(user, belt, "belt", force: true), Is.True);
            Assert.That(entities.GetComponent<MartialArtsKnowledgeComponent>(user).MartialArtsForm, Is.EqualTo(MartialArtsForms.Wrestling));
            var combos = entities.GetComponent<CanPerformComboComponent>(user);
            Assert.That(combos.AllowedCombos, Has.Count.EqualTo(7));
            Assert.That(HasChairAction(), Is.True);
            Assert.That(Summon(), Is.True);
            Assert.That(hands.TryDrop(user), Is.True);
            Assert.That(Summon(), Is.False, "No second chair while the first is nearby");
            var target = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            foreach (var attack in new[] { ComboAttackType.Harm, ComboAttackType.Disarm, ComboAttackType.Harm })
                entities.EventBus.RaiseLocalEvent(user, new ComboAttackPerformedEvent(user, target, user, attack));

            Assert.That(combos.BeingPerformed.Id, Is.EqualTo("WrestlingDdt"));
            Assert.That(combos.LastAttacks, Is.Empty);
            Assert.That(inventory.TryUnequip(user, "belt", force: true), Is.True);
            Assert.That(entities.HasComponent<MartialArtsKnowledgeComponent>(user), Is.False);
            Assert.That(entities.HasComponent<CanPerformComboComponent>(user), Is.False);
            Assert.That(HasChairAction(), Is.False);
            Assert.That(Summon(), Is.False);
            var style = entities.EnsureComponent<MartialArtsKnowledgeComponent>(user);
            style.MartialArtsForm = MartialArtsForms.CorporateJudo;
            Assert.That(inventory.TryEquip(user, belt, "belt", force: true), Is.True);
            Assert.That(inventory.TryUnequip(user, "belt", force: true), Is.True);
            Assert.That(entities.GetComponent<MartialArtsKnowledgeComponent>(user), Is.SameAs(style));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RemovingBeltReleasesSubmissionWithoutClearingTargetImmunity()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var status = server.System<StatusEffectsSystem>();
            var pulling = server.System<PullingSystem>();
            var stun = server.System<SharedStunSystem>();
            var target = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var pulled = entities.GetComponent<PullableComponent>(target);

            EntityUid AttemptHold()
            {
                var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
                var belt = entities.SpawnAttachedTo("ClothingBeltIntercontinentalChampion", map.GridCoords);
                Assert.That(inventory.TryEquip(user, belt, "belt", force: true), Is.True);
                Assert.That(stun.TryKnockdown(target, TimeSpan.FromSeconds(2), force: true), Is.True);
                Assert.That(pulling.TryStartPull(user, target, force: true), Is.True);
                for (var i = 0; i < 2; i++)
                    entities.EventBus.RaiseLocalEvent(user, new ComboAttackPerformedEvent(user, target, user, ComboAttackType.Grab));
                Assert.That(entities.GetComponent<CanPerformComboComponent>(user).BeingPerformed.Id, Is.EqualTo("WrestlingSubmission"));
                return user;
            }

            var first = AttemptHold();
            Assert.That(entities.GetComponent<ArmbarredComponent>(target).Puller, Is.EqualTo(first));
            Assert.That(inventory.TryUnequip(first, "belt", force: true), Is.True);
            Assert.That(pulled.Puller, Is.Null);
            Assert.That(entities.HasComponent<ArmbarredComponent>(target), Is.False);
            Assert.That(status.HasStatusEffect(target, "StatusEffectWrestlingRecovery"), Is.True);

            var second = AttemptHold();
            Assert.That(pulled.Puller, Is.EqualTo(second), "Ordinary pulling is unaffected");
            Assert.That(entities.HasComponent<ArmbarredComponent>(target), Is.False, "A fresh belt cannot chain submissions");
        });
        await pair.CleanReturnAsync();
    }
}
