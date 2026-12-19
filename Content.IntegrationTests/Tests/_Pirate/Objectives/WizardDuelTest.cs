// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking;
using Content.Server.Spawners.Components;
using Content.Shared.Clothing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Objectives;

[TestFixture]
public sealed class WizardDuelTest
{
    [Test]
    public async Task CourtHasSixLocationsAndIndependentSchoolThresholds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var rule = server.System<GameTicker>().AddGameRule("WizardDuel");
            var transform = server.System<SharedTransformSystem>();
            var points = em.EntityQuery<SpawnPointComponent, MetaDataComponent, TransformComponent>()
                .Where(point => point.Item2.EntityPrototype?.ID == "SpawnPointMarkerWizard")
                .Select(point => transform.GetMapCoordinates(point.Item3)).Distinct().ToArray();
            Assert.That(points, Has.Length.EqualTo(6));

            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            var antags = server.System<AntagSelectionSystem>();
            foreach (var (players, count) in new[] { (25, 3), (69, 3), (70, 4), (89, 4), (90, 5), (109, 5), (110, 6) })
                Assert.That(antags.GetTargetAntagCount((rule, selection), players), Is.EqualTo(count), $"Players {players}");

            var inventory = server.System<InventorySystem>();
            var medals = new HashSet<string>();
            var seats = new HashSet<MapCoordinates>();
            foreach (var def in selection.Definitions)
            {
                Assert.That(antags.MakeAntag((rule, selection), null, def), Is.True);
                var spawner = em.EntityQuery<GhostRoleAntagSpawnerComponent, MetaDataComponent, TransformComponent>()
                    .Single(point => point.Item2.EntityPrototype?.ID == def.SpawnerPrototype!.Value.Id);
                var point = transform.GetMapCoordinates(spawner.Item3);
                Assert.That(points, Does.Contain(point));
                Assert.That(seats.Add(point), Is.True, "Each duelist needs a separate place at the table.");
                var wizard = em.Spawn("MobHuman", point);
                var takeover = new AntagSelectLocationEvent(null, (rule, selection), wizard)
                {
                    SpawnerPrototype = def.SpawnerPrototype,
                };
                em.EventBus.RaiseLocalEvent(rule, ref takeover);
                Assert.That(takeover.Coordinates.Single(), Is.EqualTo(point), "Taking a ghost role should keep its seat.");
                server.System<LoadoutSystem>().Equip(wizard, [def.StartingGear!.Value], def.RoleLoadout);
                Assert.That(inventory.TryGetSlotEntity(wizard, "neck", out var medal), Is.True);
                Assert.That(em.GetComponent<StealTargetComponent>(medal!.Value).StealGroup.Id, Is.EqualTo("WizardMedallionCollection"));
                Assert.That(medals.Add(em.GetComponent<MetaDataComponent>(medal!.Value).EntityPrototype!.ID), Is.True);
                Assert.That(inventory.TryGetSlotEntity(wizard, "pocket1", out _), Is.True);
                Assert.That(inventory.TryGetSlotEntity(wizard, "pocket2", out _), Is.True);
            }
            Assert.That(medals, Has.Count.EqualTo(6));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OwnMedallionCountsAndGivingAwayOneLosesVictory()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var wizard = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, wizard, mind: mind.Comp);
            var objective = em.Spawn("WizardDuelistMedallionObjective", MapCoordinates.Nullspace);
            var assigned = new ObjectiveAssignedEvent(mind.Owner, mind.Comp);
            em.EventBus.RaiseLocalEvent(objective, ref assigned);
            Assert.That(assigned.Cancelled, Is.False);

            float? Progress()
            {
                var progress = new ObjectiveGetProgressEvent(mind.Owner, mind.Comp);
                em.EventBus.RaiseLocalEvent(objective, ref progress);
                return progress.Progress;
            }

            var red = em.SpawnAttachedTo("RedWizardDuelistMedallion", map.GridCoords);
            var blue = em.SpawnAttachedTo("BlueWizardDuelistMedallion", map.GridCoords);
            var yellow = em.SpawnAttachedTo("YellowWizardDuelistMedallion", map.GridCoords);
            var hands = server.System<SharedHandsSystem>();
            Assert.That(server.System<InventorySystem>().TryEquip(wizard, red, "neck", force: true), Is.True);
            Assert.That(Progress(), Is.EqualTo(1f / 3f));
            Assert.That(hands.TryPickupAnyHand(wizard, blue), Is.True);
            Assert.That(hands.TryPickupAnyHand(wizard, yellow), Is.True);
            Assert.That(Progress(), Is.EqualTo(1f));
            Assert.That(hands.TryDrop(wizard, blue), Is.True);
            Assert.That(Progress(), Is.EqualTo(2f / 3f));
        });
        await pair.CleanReturnAsync();
    }
}
