// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Pirate.UnderFurniture;
using Content.Shared.Input;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.UnderFurniture;

public sealed class UnderFurnitureTest : InteractionTest
{
    [Test]
    public async Task ItemIsPutUnderTable()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");

        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        Assert.That(HandSys.GetActiveItem((ToServer(Player), Hands)), Is.Null);
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)));
    }

    [Test]
    public async Task NothingHappensWithoutFurniture()
    {
        var item = await PlaceInHands("Crowbar");

        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        Assert.That(HandSys.GetActiveItem((ToServer(Player), Hands)), Is.EqualTo(ToServer(item)));
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)), Is.False);
    }

    [Test]
    public async Task PickingItemUpUnmarksIt()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        Target = item;
        await Interact();

        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)), Is.False);
    }

    [Test]
    public async Task RemovingFurnitureUnmarksItem()
    {
        var table = await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)));

        await Delete(table);
        await RunTicks(5);

        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)), Is.False);
    }

    [Test]
    public async Task ViewKeyFadesFurnitureAndRaisesItem()
    {
        var table = await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        var tableSprite = CEntMan.GetComponent<SpriteComponent>(ToClient(table));
        var itemSprite = CEntMan.GetComponent<SpriteComponent>(ToClient(item));
        Assert.That(itemSprite.DrawDepth, Is.LessThan(tableSprite.DrawDepth), "hidden under the table");

        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        Assert.That(tableSprite.Color.A, Is.LessThan(1f));
        Assert.That(itemSprite.DrawDepth, Is.GreaterThan(tableSprite.DrawDepth));

        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        Assert.That(tableSprite.Color.A, Is.EqualTo(1f));
        Assert.That(itemSprite.DrawDepth, Is.LessThan(tableSprite.DrawDepth));
    }

    [Test]
    public async Task ClickingTableWhileLookingUnderPutsItemUnder()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        await Interact();

        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)));
    }

    [Test]
    public async Task DroppingOnTableWhileLookingUnderPutsItemUnder()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        await PressKey(ContentKeyFunctions.Drop);
        await RunTicks(5);

        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)));
    }

    [Test]
    public async Task ClickingTableAfterLookingAwayPutsItemOnTop()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        await Interact();

        Assert.That(HandSys.GetActiveItem((ToServer(Player), Hands)), Is.Null);
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)), Is.False);
    }
}
