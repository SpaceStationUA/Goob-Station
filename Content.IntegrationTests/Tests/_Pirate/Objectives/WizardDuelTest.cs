// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Spawners.Components;
using Content.Shared.Clothing;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Robust.Shared.EntitySerialization.Systems;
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
            var rule = em.SpawnEntity("WizardDuel", MapCoordinates.Nullspace);
            var path = em.GetComponent<LoadMapRuleComponent>(rule).MapPath!.Value;
            Assert.That(server.System<MapLoaderSystem>().TryLoadMap(path, out var court, out _), Is.True);
            var id = court!.Value.Comp.MapId;
            server.System<SharedMapSystem>().InitializeMap(id);
            var points = em.EntityQuery<SpawnPointComponent, TransformComponent>()
                .Where(point => point.Item2.MapID == id).Select(point => point.Item2.Coordinates).Distinct().ToArray();
            Assert.That(points, Has.Length.EqualTo(6));

            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            var antags = server.System<AntagSelectionSystem>();
            foreach (var (players, count) in new[] { (25, 3), (69, 3), (70, 4), (89, 4), (90, 5), (109, 5), (110, 6) })
                Assert.That(antags.GetTargetAntagCount((rule, selection), players), Is.EqualTo(count), $"Players {players}");

            var inventory = server.System<InventorySystem>();
            var medals = new HashSet<string>();
            foreach (var def in selection.Definitions)
            {
                var wizard = em.SpawnEntity("MobHuman", points[medals.Count]);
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
            var wizard = em.SpawnEntity("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, wizard, mind: mind.Comp);
            var objective = em.SpawnEntity("WizardDuelistMedallionObjective", MapCoordinates.Nullspace);
            var assigned = new ObjectiveAssignedEvent(mind.Owner, mind.Comp);
            em.EventBus.RaiseLocalEvent(objective, ref assigned);
            Assert.That(assigned.Cancelled, Is.False);

            float? Progress()
            {
                var progress = new ObjectiveGetProgressEvent(mind.Owner, mind.Comp);
                em.EventBus.RaiseLocalEvent(objective, ref progress);
                return progress.Progress;
            }

            var red = em.SpawnEntity("RedWizardDuelistMedallion", map.GridCoords);
            var blue = em.SpawnEntity("BlueWizardDuelistMedallion", map.GridCoords);
            var yellow = em.SpawnEntity("YellowWizardDuelistMedallion", map.GridCoords);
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
