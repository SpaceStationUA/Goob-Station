// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.AudioMuffle;
using Content.Shared._Pirate.AudioMuffle;
using Content.Shared.Movement.Systems;
using Content.Shared.Silicons.StationAi;
using Content.Shared.StationAi;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Audio;

[TestFixture]
public sealed class AudioMuffleMovementTest
{
    [Test]
    public async Task WalkingReusesNodesAndRefreshesBlockersAfterSpace()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitPost(() =>
        {
            var maps = pair.Server.System<SharedMapSystem>();
            for (var i = 1; i <= 4; i++)
                maps.SetTile(map.Grid, new Vector2i(i, 0), map.Tile.Tile);
        });
        await pair.RunTicksSync(10);

        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var audio = client.System<AudioMuffleSystem>();
            var transform = client.System<SharedTransformSystem>();
            EntityCoordinates At(int x) => new(map.CGridUid, x + 0.5f, 0.5f);
            var listener = entities.SpawnAtPosition(null, At(0));
            var door = entities.SpawnAtPosition(null, At(2));
            var blocker = entities.AddComponent<SoundBlockerComponent>(door);
            blocker.SoundBlockPercent = 0.5f;
            var first = Vector2i.Zero;
            var middle = new Vector2i(1, 0);
            var entrance = new Vector2i(2, 0);
            var end = new Vector2i(4, 0);

            void Move(int x)
            {
                transform.SetCoordinates(listener, At(x));
                audio.PlayerMoved(listener, transform.GetMapCoordinates(listener));
            }

            Move(0);
            var root = audio.TileDataDict[first];
            var next = audio.TileDataDict[middle];
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(8f));

            // A closed door adds four to the cost. Opening it must not retain the old weight.
            blocker.Active = false;
            audio.ResetBlockerMuffle(listener, (door, null, blocker));
            audio.RefreshPaths();
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(4f));
            Move(1);
            Assert.That(audio.TileDataDict[middle], Is.SameAs(next));
            Assert.That(next.Previous, Is.Null);
            Assert.That(next.TotalCost, Is.Zero);
            Assert.That(root.Previous, Is.SameAs(next));
            Assert.That(root.Next, Is.Empty);
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(3f));

            blocker.Active = true;
            Move(0);
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(8f));
            var graph = audio.TileDataDict;
            Move(0);
            Assert.That(audio.TileDataDict, Is.SameAs(graph));

            Move(20);
            Move(21);
            Assert.That(audio.TileDataDict, Is.Empty);
            Assert.That(audio.ReverseBlockerIndicesDict, Is.Empty);
            Assert.That(blocker.Indices, Is.Null);

            Move(1);
            Assert.That(blocker.Indices, Is.EqualTo(entrance));
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(7f));
            audio.ResetBlockerMuffle(listener, (door, null, blocker), newPosition: MapCoordinates.Nullspace);
            audio.RefreshPaths();
            Assert.That(blocker.Indices, Is.Null);
            Assert.That(audio.ReverseBlockerIndicesDict.ContainsKey(entrance), Is.False);
            Assert.That(audio.TileDataDict[end].TotalCost, Is.EqualTo(3f));
            entities.DeleteEntity(door);
            entities.DeleteEntity(listener);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(0.9f, 6f)] // The closed door is cheaper than the wall.
    [TestCase(0.2f, 3f)] // The side route becomes cheaper than the closed door.
    public async Task StationaryListenerUsesCheapestRouteAfterDoorChanges(float sideBlock, float closedCost)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        await pair.Server.WaitPost(() =>
        {
            var maps = pair.Server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            for (var x = 0; x <= 2; x++)
                maps.SetTile(map.Grid, new Vector2i(x, 1), map.Tile.Tile);
        });
        await pair.RunTicksSync(10);

        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var audio = client.System<AudioMuffleSystem>();
            EntityCoordinates At(int x, int y) => new(map.CGridUid, x + 0.5f, y + 0.5f);
            var listener = entities.SpawnAtPosition(null, At(0, 0));
            var side = entities.SpawnAtPosition(null, At(0, 1));
            entities.AddComponent<SoundBlockerComponent>(side).SoundBlockPercent = sideBlock;
            var door = entities.SpawnAtPosition(null, At(1, 0));
            var blocker = entities.AddComponent<SoundBlockerComponent>(door);
            blocker.SoundBlockPercent = 0.5f;
            blocker.Active = false;

            void AssertCosts(float cost)
            {
                Assert.That(audio.TileDataDict[new Vector2i(1, 1)].TotalCost, Is.EqualTo(cost));
                Assert.That(audio.TileDataDict[new Vector2i(2, 1)].TotalCost, Is.EqualTo(cost + 1f));
            }

            audio.PlayerMoved(listener, client.System<SharedTransformSystem>().GetMapCoordinates(listener));
            AssertCosts(2f);
            blocker.Active = true;
            audio.ResetBlockerMuffle(listener, (door, null, blocker));
            audio.RefreshPaths();
            AssertCosts(closedCost);
            blocker.Active = false;
            audio.ResetBlockerMuffle(listener, (door, null, blocker));
            audio.RefreshPaths();
            AssertCosts(2f);

            entities.DeleteEntity(door);
            entities.DeleteEntity(side);
            entities.DeleteEntity(listener);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StationaryAiFollowsTheNextCameraWhenVisionIsDisabled()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        EntityUid near = default;
        EntityUid far = default;
        await server.WaitPost(() =>
        {
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var start = new EntityCoordinates(map.Grid, 0.5f, 0.5f);
            var user = entities.SpawnAtPosition(null, start);
            entities.AddComponent<EyeComponent>(user);
            var eye = entities.SpawnAtPosition(null, start);
            entities.AddComponent<AiEyeComponent>(eye);
            server.System<SharedMoverController>().SetRelay(user, eye);
            near = entities.SpawnAtPosition(null, start);
            far = entities.SpawnAtPosition(null, new EntityCoordinates(map.Grid, 1.5f, 0.5f));
            entities.AddComponent<StationAiVisionComponent>(near);
            entities.AddComponent<StationAiVisionComponent>(far);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
        });
        await pair.RunTicksSync(10);

        Task AssertCamera(EntityUid camera, int x) => pair.Client.WaitAssertion(() =>
        {
            var audio = pair.Client.System<AudioMuffleSystem>();
            audio.FrameUpdate(0f);
            Assert.That(audio.ResolvePlayer(), Is.EqualTo(pair.ToClientUid(camera)));
            Assert.That(audio.OldPlayerTile, Is.EqualTo(new Vector2i(x, 0)));
        });

        await AssertCamera(near, 0);
        await server.WaitPost(() =>
        {
            var vision = entities.GetComponent<StationAiVisionComponent>(near);
            server.System<SharedStationAiSystem>().SetVisionEnabled((near, vision), false);
        });
        await pair.RunTicksSync(10);
        await AssertCamera(far, 1);
        await pair.CleanReturnAsync();
    }
}
