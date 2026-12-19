// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.AudioMuffle;
using Content.Shared._Pirate.AudioMuffle;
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
            entities.DeleteEntity(door);
            entities.DeleteEntity(listener);
        });
        await pair.CleanReturnAsync();
    }
}
