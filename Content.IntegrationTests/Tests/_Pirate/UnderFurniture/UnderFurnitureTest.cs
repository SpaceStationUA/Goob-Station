// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Verbs;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.GameTicking;
using Content.Shared._Pirate.UnderFurniture;
using Content.Shared.Input;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Mind;
using Content.Shared.Storage.EntitySystems;
using System.Linq;
using System.Numerics;
using Robust.Shared;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;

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
        Assert.That(Opacity(tableSprite), Is.LessThan(1f));
        Assert.That(itemSprite.DrawDepth, Is.GreaterThan(tableSprite.DrawDepth));

        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        Assert.That(Opacity(tableSprite), Is.EqualTo(1f));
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

        var counter = SEntMan.System<PutDownCounterSystem>();
        var before = counter.Count;
        await PressKey(ContentKeyFunctions.Drop);
        await RunTicks(5);

        Assert.That(counter.Count, Is.EqualTo(before + 1));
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

    // SpriteFadeSystem remembers and restores the colour of the whole sprite, so the view must not touch it.
    [Test]
    public async Task ViewLeavesSpriteColourToSpriteFade()
    {
        var table = await SpawnTarget("Table");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        var sprite = CEntMan.GetComponent<SpriteComponent>(ToClient(table));
        Assert.That(Opacity(sprite), Is.LessThan(1f));
        Assert.That(sprite.Color.A, Is.EqualTo(1f));
    }

    [Test]
    public async Task UnanchoredFurnitureTurnsOpaqueAgain()
    {
        var table = await SpawnTarget("Table");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        await Server.WaitPost(() => Transform.Unanchor(ToServer(table)));
        await RunTicks(10);

        Assert.That(Opacity(CEntMan.GetComponent<SpriteComponent>(ToClient(table))), Is.EqualTo(1f));
    }

    [Test]
    public async Task DroppingVirtualItemPlacesNothing()
    {
        var table = await SpawnTarget("Table");
        var pulled = await Spawn("Crowbar");
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        await Server.WaitPost(() => SEntMan.System<SharedVirtualItemSystem>()
            .TrySpawnVirtualItemInHand(ToServer(pulled), ToServer(Player)));
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<VirtualItemComponent>(HandSys.GetActiveItem((ToServer(Player), Hands))));

        var counter = SEntMan.System<PutDownCounterSystem>();
        var before = counter.Count;
        await PressKey(ContentKeyFunctions.Drop);
        await RunTicks(5);

        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.Null);
        Assert.That(counter.Count, Is.EqualTo(before));
        Assert.That(SEntMan.HasComponent<CoveringFurnitureComponent>(ToServer(table)), Is.False);
    }

    private sealed class PutDownCounterSystem : EntitySystem
    {
        public int Count { get; private set; }

        public override void Initialize()
        {
            base.Initialize();
            SubscribeLocalEvent<HeldItemPutDownEvent>((ref HeldItemPutDownEvent _) => Count++);
        }
    }

    [Test]
    public async Task DeletedItemIsForgotten()
    {
        var table = await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        await Delete(item);
        await RunTicks(5);

        Assert.That(SEntMan.GetComponent<CoveringFurnitureComponent>(ToServer(table)).Items, Is.Empty);
    }

    [Test]
    public async Task FurnitureAppearingWhileLookingIsFaded()
    {
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);

        var table = await SpawnTarget("Table");
        await RunTicks(5);

        Assert.That(Opacity(CEntMan.GetComponent<SpriteComponent>(ToClient(table))), Is.LessThan(1f));
    }

    [Test]
    public async Task ViewAndDropWorkWithoutPrediction()
    {
        var predict = Client.CfgMan.GetCVar(CVars.NetPredict);
        await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredict, false));
        try
        {
            var table = await SpawnTarget("Table");
            var item = await PlaceInHands("Crowbar");
            var sprite = CEntMan.GetComponent<SpriteComponent>(ToClient(table));

            await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
            await RunTicks(10);
            Assert.That(Opacity(sprite), Is.LessThan(1f));

            await PressKey(ContentKeyFunctions.Drop);
            await RunTicks(10);
            Assert.That(CEntMan.HasComponent<UnderFurnitureComponent>(ToClient(item)));

            await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
            await RunTicks(10);
            Assert.That(Opacity(sprite), Is.EqualTo(1f));
        }
        finally
        {
            await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredict, predict));
        }
    }

    [Test]
    public async Task ItemStaysUnderAfterLeavingPvs()
    {
        var pvs = Server.CfgMan.GetCVar(CVars.NetPVS);
        var predict = Client.CfgMan.GetCVar(CVars.NetPredict);
        await Server.WaitPost(() => Server.CfgMan.SetCVar(CVars.NetPVS, true));
        await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredict, false));
        try
        {
            var table = await SpawnTarget("Table");
            var item = await PlaceInHands("Crowbar");
            await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
            await RunTicks(10);

            var home = SEntMan.GetCoordinates(PlayerCoords);
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home.Offset(new Vector2(200f, 0f))));
            await RunTicks(60);
            var meta = CEntMan.GetComponent<MetaDataComponent>(ToClient(item));
            Assert.That(meta.Flags.HasFlag(MetaDataFlags.Detached), "the item should have left PVS");

            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home));
            await RunTicks(60);

            Assert.That(CEntMan.HasComponent<UnderFurnitureComponent>(ToClient(item)));
            var tableSprite = CEntMan.GetComponent<SpriteComponent>(ToClient(table));
            var itemSprite = CEntMan.GetComponent<SpriteComponent>(ToClient(item));
            Assert.That(itemSprite.DrawDepth, Is.LessThan(tableSprite.DrawDepth));

            await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
            await RunTicks(10);
            Assert.That(Opacity(tableSprite), Is.LessThan(1f));
            Assert.That(itemSprite.DrawDepth, Is.GreaterThan(tableSprite.DrawDepth));

            // Leaving and returning with the view still on keeps the furniture faded.
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home.Offset(new Vector2(200f, 0f))));
            await RunTicks(60);
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home));
            await RunTicks(60);
            Assert.That(Opacity(tableSprite), Is.LessThan(1f));

            // Toggling away from the table must update the paused item's draw depth too.
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home.Offset(new Vector2(200f, 0f))));
            await RunTicks(60);
            Assert.That(meta.Flags.HasFlag(MetaDataFlags.Detached));
            await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
            await RunTicks(10);
            await Server.WaitPost(() => Transform.SetCoordinates(SPlayer, home));
            await RunTicks(60);
            Assert.That(Opacity(tableSprite), Is.EqualTo(1f));
            Assert.That(itemSprite.DrawDepth, Is.LessThan(tableSprite.DrawDepth));
        }
        finally
        {
            await Client.WaitPost(() => Client.CfgMan.SetCVar(CVars.NetPredict, predict));
            await Server.WaitPost(() => Server.CfgMan.SetCVar(CVars.NetPVS, pvs));
        }
    }

    [Test]
    public async Task CannotReachTableFromInsideCloset()
    {
        await SpawnTarget("Table");
        var closet = await Spawn("ClosetSteelBase", PlayerCoords);
        var item = await PlaceInHands("Crowbar");
        await Server.WaitPost(() => SEntMan.System<SharedEntityStorageSystem>().Insert(SPlayer, ToServer(closet)));
        await RunTicks(10);

        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(10);

        Assert.That(HandSys.GetActiveItem((ToServer(Player), Hands)), Is.EqualTo(ToServer(item)));
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task LosingTheBodyStopsLookingUnder(bool canReturn)
    {
        var minds = SEntMan.System<SharedMindSystem>();
        EntityUid mind = default;
        await Server.WaitPost(() =>
        {
            mind = minds.CreateMind(ServerSession.UserId);
            minds.TransferTo(mind, SPlayer);
        });
        await RunTicks(5);
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<LookingUnderFurnitureComponent>(SPlayer));

        await Server.WaitPost(() =>
        {
            if (canReturn)
            {
                var ghost = SEntMan.SpawnEntity(GameTicker.ObserverPrototypeName, SEntMan.GetCoordinates(PlayerCoords));
                minds.Visit(mind, ghost);
            }
            else
                minds.TransferTo(mind, null);
        });
        await RunTicks(5);

        Assert.That(SEntMan.HasComponent<LookingUnderFurnitureComponent>(SPlayer), Is.False);
        if (!canReturn)
            return;

        await Server.WaitPost(() => minds.UnVisit(mind));
        await RunTicks(5);
        Assert.That(ServerSession.AttachedEntity, Is.EqualTo(SPlayer));
        Assert.That(CEntMan.HasComponent<LookingUnderFurnitureComponent>(CPlayer), Is.False);
    }

    [Test]
    public async Task OnlyNormalDropDismissesArcaneBarrage()
    {
        await SpawnTarget("Table");
        var item = ToServer(await PlaceInHands("ArcaneBarrage"));
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);
        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.EqualTo(item));
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(item), Is.False);

        await PressKey(ContentKeyFunctions.Drop);
        await RunTicks(5);
        Assert.That(SEntMan.EntityExists(item), Is.False);
    }

    [Test]
    public async Task FloorBesideRoundTableIsNotUnderIt()
    {
        var table = await SpawnTarget("TableRoundWood");
        var item = await PlaceInHands("Crowbar");
        var centre = SEntMan.GetCoordinates(TargetCoords);

        await PressKey(ContentKeyFunctions.PlaceUnderFurniture,
            coordinates: SEntMan.GetNetCoordinates(centre.Offset(new Vector2(0.4f, 0.4f))));
        await RunTicks(5);

        Assert.That(HandSys.GetActiveItem((ToServer(Player), Hands)), Is.EqualTo(ToServer(item)));

        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)));

        // Pushing it from under the round top into the corner of the same tile uncovers it.
        await Server.WaitPost(() => Transform.SetCoordinates(ToServer(item), centre.Offset(new Vector2(0.4f, 0.4f))));
        await RunTicks(5);
        Assert.That(SEntMan.HasComponent<UnderFurnitureComponent>(ToServer(item)), Is.False);
    }

    [Test]
    public async Task HiddenItemIsNotInTheContextMenu()
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(5);

        Assert.That(await InContextMenu(item), Is.False);

        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(5);
        Assert.That(await InContextMenu(item));
    }

    // A removed mark lingers while the client re-predicts, and the view must not hide the item again through it.
    [TestCase(0)]
    [TestCase(1)]
    [TestCase(2)]
    public async Task SwitchingViewWhilePickingUpKeepsDrawDepth(int ticksBetween)
    {
        await SpawnTarget("Table");
        var item = await PlaceInHands("Crowbar");
        await RunTicks(5);
        var sprite = CEntMan.GetComponent<SpriteComponent>(ToClient(item));
        var depth = sprite.DrawDepth;
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await PressKey(ContentKeyFunctions.PlaceUnderFurniture);
        await RunTicks(10);
        Assert.That(sprite.DrawDepth, Is.Not.EqualTo(depth));

        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Down, cursorEntity: item);
        await SetKey(EngineKeyFunctions.Use, BoundKeyState.Up, cursorEntity: item);
        await RunTicks(ticksBetween);
        await PressKey(ContentKeyFunctions.ToggleUnderFurnitureView);
        await RunTicks(10);

        Assert.That(HandSys.GetActiveItem((SPlayer, Hands)), Is.EqualTo(ToServer(item)));
        Assert.That(CEntMan.HasComponent<LookingUnderFurnitureComponent>(CPlayer), Is.False);
        Assert.That(sprite.DrawDepth, Is.EqualTo(depth));
    }

    private async Task<bool> InContextMenu(NetEntity item)
    {
        var found = false;
        await Client.WaitPost(() =>
        {
            var pos = CEntMan.System<SharedTransformSystem>().ToMapCoordinates(CEntMan.GetCoordinates(TargetCoords));
            // The headless client cannot run the field of view check, and it is not what is tested here.
            var eye = Client.ResolveDependency<IEyeManager>().CurrentEye;
            var drawFov = eye.DrawFov;
            try
            {
                eye.DrawFov = false;
                if (CEntMan.System<VerbSystem>().TryGetEntityMenuEntities(pos, out var entities))
                    found = entities.Contains(ToClient(item));
            }
            finally
            {
                eye.DrawFov = drawFov;
            }
        });
        return found;
    }

    private static float Opacity(SpriteComponent sprite)
    {
        var layers = sprite.AllLayers.OfType<SpriteComponent.Layer>().Where(layer => layer.Visible);
        return sprite.Color.A * layers.Max(layer => layer.Color.A);
    }
}
