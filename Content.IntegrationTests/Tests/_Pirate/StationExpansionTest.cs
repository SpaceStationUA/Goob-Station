// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Server.Examine;
using Content.Server.Radiation.Components;
using Content.Server.Radiation.Systems;
using Content.Shared._EstacaoPirata.Cards.Card;
using Content.Shared._EstacaoPirata.Cards.Stack;
using Content.Shared.Interaction;
using Content.Shared.Paper;
using Content.Shared.Radiation.Components;
using Content.Shared.Storage;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate;

public sealed class StationExpansionTest
{
    [Test]
    public async Task EvacPodHasTenSealedDecksWithUniqueCards()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var player = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var box = em.SpawnAttachedTo("BoxPlaysetEvacPod", map.GridCoords);
            string Id(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
            EntityUid[] Contents(EntityUid uid) => em.GetComponent<StorageComponent>(uid).Container.ContainedEntities.ToArray();

            var items = Contents(box);
            Assert.That(items.Count(uid => Id(uid) == "EvacPodCarpet"), Is.EqualTo(18));
            var book = items.Single(uid => Id(uid) == "BookEvacPodStandartRules");
            Assert.That(em.GetComponent<PaperComponent>(book).Content, Does.Contain("EvacPod"));

            var boxes = items.Where(uid => Id(uid).StartsWith("CardBoxEvacPod")).ToArray();
            Assert.That(boxes.Select(Id).Distinct().Count(), Is.EqualTo(10));
            var names = new HashSet<string>();
            var loc = server.ResolveDependency<ILocalizationManager>();
            foreach (var pack in boxes)
            {
                Assert.That(Contents(pack), Is.Empty);
                if (names.Count == 0)
                {
                    var otherDeck = em.SpawnAttachedTo("CardDeckBase", map.GridCoords);
                    var storage = em.GetComponent<StorageComponent>(pack).Container;
                    Assert.That(server.System<SharedContainerSystem>().Insert(otherDeck, storage), Is.False);

                    // Opening via the context menu never raises ActivateInWorldEvent.
                    var opened = new BoundUIOpenedEvent(StorageComponent.StorageUiKey.Key, pack, player);
                    em.EventBus.RaiseLocalEvent(pack, opened);
                    Assert.That(Contents(pack), Has.Length.EqualTo(1));
                }
                em.EventBus.RaiseLocalEvent(pack, new ActivateInWorldEvent(player, pack, true));
                var deck = Contents(pack).Single();
                var group = Id(pack)["CardBoxEvacPod".Length..];
                Assert.That(Id(deck), Is.EqualTo("CardDeckEvacPod" + group));
                var stack = em.GetComponent<CardStackComponent>(deck);
                Assert.That(stack.Cards, Is.Not.Empty);
                foreach (var uid in stack.Cards)
                {
                    var card = em.GetComponent<CardComponent>(uid);
                    Assert.That(Id(uid), Does.StartWith("CardEvacPod" + group));
                    Assert.That(card.Flipped, Is.True, Id(uid));
                    Assert.That(names.Add(card.Name), Is.True, card.Name);
                    Assert.That(loc.HasString(card.Name), Is.True, card.Name);
                }
            }
            Assert.That(names, Has.Count.EqualTo(296));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("WindowOneWayDirectional")]
    [TestCase("WindowOneWay")]
    public async Task ObservationWindowAllowsExaminationFromOnlyOneSide(string prototype)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        EntityUid pane = default;
        await server.WaitPost(() => pane = server.EntMan.SpawnAttachedTo(prototype, map.GridCoords));
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var examine = server.System<ExamineSystem>();
            var center = server.System<SharedTransformSystem>().GetWorldPosition(pane);
            var observer = new MapCoordinates(center + Vector2.UnitY * 2, map.MapId);
            var subject = new MapCoordinates(center - Vector2.UnitY * 2, map.MapId);
            Assert.That(examine.InRangeUnOccluded(observer, subject, 5f, null), Is.True);
            Assert.That(examine.InRangeUnOccluded(subject, observer, 5f, null), Is.False);

            if (prototype != "WindowOneWayDirectional")
                return;

            // On Kettle the pane faces west. A target near the south edge is still behind it.
            server.System<SharedTransformSystem>().SetLocalRotation(pane, Angle.FromDegrees(-90));
            var origin = new EntityCoordinates(map.Grid, server.EntMan.GetComponent<TransformComponent>(pane).LocalPosition);
            var left = server.EntMan.SpawnAttachedTo(null, origin.Offset(new Vector2(-1f, -0.4f)));
            var right = server.EntMan.SpawnAttachedTo(null, origin.Offset(new Vector2(0f, -0.4f)));
            Assert.That(examine.InRangeUnOccluded(left, right, 5f), Is.False);
            Assert.That(examine.InRangeUnOccluded(left, right, 5f, viewFromTarget: true), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RadiationBagShieldsItemsInsideNestedContainers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var containers = server.System<SharedContainerSystem>();
            var radiation = server.System<RadiationSystem>();
            var box = em.SpawnAttachedTo("BoxBodyBagRadiation", map.GridCoords);
            var bags = em.GetComponent<StorageComponent>(box).Container.ContainedEntities;
            Assert.That(bags, Has.Count.EqualTo(4));
            foreach (var folded in bags)
                Assert.That(em.GetComponent<MetaDataComponent>(folded).EntityPrototype!.ID, Is.EqualTo("BodyBagRadiationFolded"));

            var bag = em.SpawnAttachedTo("BodyBagRadiation", map.GridCoords);
            var body = em.SpawnAttachedTo(null, map.GridCoords);
            var source = em.SpawnAttachedTo(null, map.GridCoords);
            em.AddComponent<RadiationSourceComponent>(source).Intensity = 4;
            var receiver = em.SpawnAttachedTo(null, map.GridCoords.Offset(Vector2.UnitX));
            var sensor = em.AddComponent<RadiationReceiverComponent>(receiver);
            Assert.That(containers.Insert(source, containers.EnsureContainer<Container>(body, "pocket")), Is.True);
            radiation.Update(radiation.GridcastUpdateRate);
            Assert.That(sensor.CurrentRadiation, Is.Positive);

            var storage = containers.GetContainer(bag, "entity_storage");
            Assert.That(containers.Insert(body, storage), Is.True);
            radiation.Update(radiation.GridcastUpdateRate);
            Assert.That(sensor.CurrentRadiation, Is.Zero);
            Assert.That(containers.Remove(body, storage), Is.True);
            radiation.Update(radiation.GridcastUpdateRate);
            Assert.That(sensor.CurrentRadiation, Is.Positive);
        });
        await pair.CleanReturnAsync();
    }
}
