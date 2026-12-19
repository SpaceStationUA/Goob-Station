// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Server.GPS;
using Content.Shared._Pirate.GPS;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Light.Components;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Crew;

[TestFixture]
public sealed class CrewToolsTest
{
    [Test]
    public async Task BackpackResizesWelderAtEdgeWithoutOverwritingItsNeighbour()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var storage = server.System<SharedStorageSystem>();
            var toggle = server.System<ItemToggleSystem>();
            var bag = entities.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var welder = entities.SpawnAttachedTo("Welder", map.GridCoords);
            var lighter = entities.SpawnAttachedTo("Lighter", map.GridCoords);
            var contents = entities.GetComponent<StorageComponent>(bag);
            var edge = new ItemStorageLocation(Angle.Zero, new Vector2i(6, 0));
            var inside = new ItemStorageLocation(Angle.Zero, new Vector2i(3, 0));
            Assert.That(storage.InsertAt(bag, welder, edge, out _), Is.True);
            Assert.That(storage.InsertAt(bag, lighter, inside, out _), Is.True);

            Assert.That(toggle.TryActivate(welder), Is.False);
            Assert.That(contents.StoredItems[welder], Is.EqualTo(edge));
            Assert.That(contents.StoredItems[lighter], Is.EqualTo(inside));

            var free = new ItemStorageLocation(Angle.Zero, Vector2i.Zero);
            Assert.That(storage.TrySetItemStorageLocation(lighter, bag, free), Is.True);
            Assert.That(toggle.TryActivate(welder), Is.True);
            Assert.That(contents.StoredItems[welder], Is.EqualTo(inside));
            Assert.That(contents.StoredItems[lighter], Is.EqualTo(free));
            Assert.That(contents.Container.Contains(welder), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LightReplacerCollectsLooseWorkingBulbsAndLeavesStoredOrBrokenOnes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var user = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var replacer = entities.SpawnAttachedTo("LightReplacerEmpty", map.GridCoords);
            var tube = entities.SpawnAttachedTo("LightTube", map.GridCoords);
            var bulb = entities.SpawnAttachedTo("LightBulb", map.GridCoords);
            var broken = entities.SpawnAttachedTo("LightBulbBroken", map.GridCoords);
            var bag = entities.SpawnAttachedTo("ClothingBackpack", map.GridCoords);
            var spare = entities.SpawnAttachedTo("LightBulb", map.GridCoords);
            Assert.That(server.System<SharedStorageSystem>().Insert(bag, spare, out _), Is.True);

            var click = new AfterInteractEvent(user, replacer, tube, map.GridCoords, true);
            entities.EventBus.RaiseLocalEvent(replacer, click);
            var contents = entities.GetComponent<LightReplacerComponent>(replacer).InsertedBulbs;
            Assert.That(click.Handled, Is.True);
            Assert.That(contents.Contains(tube), Is.True);
            Assert.That(contents.Contains(bulb), Is.True);
            Assert.That(contents.Contains(broken), Is.False);
            Assert.That(entities.GetComponent<StorageComponent>(bag).Container.Contains(spare), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}

public sealed class GpsWaypointsTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task WaypointsAreBoundedAndIndependentFromPartnerTracking()
    {
        var device = await PlaceInHands("HandheldGPSBasic");
        await UseInHand();
        await RunTicks(15);
        var partner = Player;
        await SendBui(GpsUiKey.Key, new GpsSetTrackedEntityMessage(partner), device);
        await SendBui(GpsUiKey.Key, new GpsAddWaypointMessage("  A  "), device);
        await SendBui(GpsUiKey.Key, new GpsAddWaypointMessage("0123456789abc"), device);
        await SendBui(GpsUiKey.Key, new GpsAddWaypointMessage("B"), device);
        await SendBui(GpsUiKey.Key, new GpsAddWaypointMessage("C"), device);
        await SendBui(GpsUiKey.Key, new GpsAddWaypointMessage("D"), device);
        var gps = SEntMan.GetComponent<GPSComponent>(ToServer(device));
        var points = SEntMan.GetComponent<GpsWaypointsComponent>(ToServer(device)).Points;
        Assert.That(points, Has.Count.EqualTo(3));
        Assert.That(points[0].Name, Is.EqualTo("A"));
        Assert.That(points[2].Name, Is.EqualTo("C"));
        var first = points[0].Id;
        await SendBui(GpsUiKey.Key, new GpsRemoveWaypointMessage(first), device);
        await SendBui(GpsUiKey.Key, new GpsRemoveWaypointMessage(first), device);
        Assert.That(points, Has.Count.EqualTo(2));
        Assert.That(points[0].Name, Is.EqualTo("B"));
        Assert.That(gps.TrackedEntity, Is.EqualTo(partner));
        Assert.That(gps.InDistress, Is.False);
    }
}
