// SPDX-License-Identifier: MIT

using System.Linq;
using System.Numerics;
using Content.Client._Pirate.Buckle;
using Content.Shared.Buckle;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Buckle;

[TestFixture]
[TestOf(typeof(StrapOverlaySystem))]
public sealed class StrapOverlaySortTest
{
    [TestCase(180.0, true)]
    [TestCase(0.0, false)]
    public async Task SeatCoversOnlyTheSitter(double seatAngle, bool northCover)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;

        EntityUid seat = default, sitter = default, front = default, center = default, back = default;
        await server.WaitPost(() =>
        {
            var ents = server.EntMan;
            var transforms = ents.System<SharedTransformSystem>();
            seat = ents.SpawnAtPosition("ComfyChair", map.GridCoords);
            transforms.SetLocalRotation(seat, Angle.FromDegrees(seatAngle));

            var seatCoords = transforms.GetMoverCoordinates(seat);
            sitter = ents.SpawnAtPosition("MobHuman", seatCoords);
            front = ents.SpawnAtPosition("MobHuman", seatCoords.Offset(new Vector2(0f, -0.2f)));
            center = ents.SpawnAtPosition("MobHuman", seatCoords);
            back = ents.SpawnAtPosition("MobHuman", seatCoords.Offset(new Vector2(0f, 0.3f)));

            Assert.That(ents.System<SharedBuckleSystem>().TryBuckle(sitter, sitter, seat), Is.True);
            server.System<SharedViewSubscriberSystem>().AddViewSubscriber(sitter, pair.Player!);
        });

        await pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            var ents = client.EntMan;
            var sprites = ents.System<SpriteSystem>();
            var transforms = ents.System<SharedTransformSystem>();
            var eye = client.ResolveDependency<IEyeManager>().CurrentEye.Rotation;

            var proxy = FindProxy(ents, pair.ToClientUid(seat));
            Assert.That(proxy.IsValid(), Is.True, "no proxy on the occupied seat");

            // The engine's y-sort key: the bottom edge of the sprite bounds on the screen.
            // Larger = higher on the screen = drawn first (behind).
            float Bottom(EntityUid uid)
            {
                var sprite = ents.GetComponent<SpriteComponent>(uid);
                var (pos, rot) = transforms.GetWorldPositionRotation(uid);
                var box = sprites.CalculateBounds((uid, sprite), pos, rot, eye);
                return new[] { box.BottomLeft, box.BottomRight, box.TopLeft, box.TopRight }
                    .Min(c => eye.RotateVec(c).Y);
            }

            var proxySprite = ents.GetComponent<SpriteComponent>(proxy);
            var cSitter = pair.ToClientUid(sitter);
            var sitterSprite = ents.GetComponent<SpriteComponent>(cSitter);

            var proxyBottom = Bottom(proxy);
            var sitterBottom = Bottom(cSitter);
            var frontBottom = Bottom(pair.ToClientUid(front));
            var centerBottom = Bottom(pair.ToClientUid(center));
            var backBottom = Bottom(pair.ToClientUid(back));
            var values = $"proxy {proxyBottom}, sitter {sitterBottom}, front {frontBottom}, center {centerBottom}, back {backBottom}";

            Assert.Multiple(() =>
            {
                Assert.That(proxySprite.DrawDepth, Is.EqualTo(sitterSprite.DrawDepth), "proxy must sort with mobs");
                Assert.That(proxySprite.RenderOrder, Is.EqualTo(sitterSprite.RenderOrder));
                Assert.That(proxyBottom, Is.LessThan(sitterBottom), $"seat must be in front of the sitter: {values}");
                Assert.That(frontBottom, Is.LessThan(proxyBottom), $"mob in front must not be covered: {values}");
                Assert.That(backBottom, Is.GreaterThan(proxyBottom), $"mob behind must be covered: {values}");

                // North: the sitter is a little above the seat centre, so a mob at the centre is in front of it.
                if (northCover)
                    Assert.That(centerBottom, Is.LessThan(proxyBottom), $"mob at the seat centre must not be covered: {values}");
            });
        });

        await server.WaitPost(() => server.System<SharedBuckleSystem>().Unbuckle(sitter, null));
        await pair.RunTicksSync(10);
        await client.WaitAssertion(() =>
        {
            Assert.That(FindProxy(client.EntMan, pair.ToClientUid(seat)).IsValid(), Is.False);
        });

        await pair.CleanReturnAsync();
    }
    [Test]
    public async Task ViewRotationUpdatesNorthCover()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var client = pair.Client;
        var eye = client.ResolveDependency<IEyeManager>();

        EntityUid seat = default;
        await server.WaitPost(() =>
        {
            var ents = server.EntMan;
            seat = ents.SpawnAtPosition("Chair", map.GridCoords);
            ents.System<SharedTransformSystem>().SetLocalRotation(seat, Angle.FromDegrees(90)); // faces east

            var sitter = ents.SpawnAtPosition("MobHuman", ents.System<SharedTransformSystem>().GetMoverCoordinates(seat));
            Assert.That(ents.System<SharedBuckleSystem>().TryBuckle(sitter, sitter, seat), Is.True);
            // Subscribe without attaching so the sitter's eye lerping cannot reset the test rotation.
            server.System<SharedViewSubscriberSystem>().AddViewSubscriber(sitter, pair.Player!);
        });

        await pair.RunTicksSync(10);
        await client.WaitAssertion(() =>
            Assert.That(FindProxy(client.EntMan, pair.ToClientUid(seat)).IsValid(), Is.False, "east: no cover"));

        // Screen angle = world rotation + eye rotation: 90 + 90 = 180 degrees, north.
        var oldRotation = eye.CurrentEye.Rotation;
        await client.WaitPost(() => eye.CurrentEye.Rotation = Angle.FromDegrees(90));
        await pair.RunTicksSync(5);
        await client.WaitAssertion(() =>
            Assert.That(FindProxy(client.EntMan, pair.ToClientUid(seat)).IsValid(), Is.True, "north on screen: cover"));

        await client.WaitPost(() => eye.CurrentEye.Rotation = oldRotation);
        await pair.RunTicksSync(5);
        await client.WaitAssertion(() =>
            Assert.That(FindProxy(client.EntMan, pair.ToClientUid(seat)).IsValid(), Is.False, "east again: no cover"));

        await pair.CleanReturnAsync();
    }

    private static EntityUid FindProxy(IEntityManager ents, EntityUid seat)
    {
        var children = ents.GetComponent<TransformComponent>(seat).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (ents.GetComponent<MetaDataComponent>(child).EntityPrototype?.ID == "StrapOverlayVisual")
                return child;
        }

        return EntityUid.Invalid;
    }
}
