// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Shared._Pirate.Buckle;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Buckle;

[TestFixture]
[TestOf(typeof(StrapSitterRaiseSystem))]
public sealed class StrapSitterRaiseTest
{
    [Test]
    public async Task SitterIsRaisedInAllDirections()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var ents = pair.Server.ResolveDependency<IEntityManager>();

        await pair.Server.WaitAssertion(() =>
        {
            var transforms = ents.System<SharedTransformSystem>();
            var buckleSystem = ents.System<SharedBuckleSystem>();

            var rider = ents.SpawnAtPosition("MobHuman", map.GridCoords);
            var seat = ents.SpawnAtPosition("StoolBar", map.GridCoords);
            var strap = ents.GetComponent<StrapComponent>(seat);
            var buckle = ents.GetComponent<BuckleComponent>(rider);
            var raise = new Vector2(0f, ents.GetComponent<StrapSitterRaiseComponent>(seat).Pixels / 32f);

            Assert.That(raise.Y, Is.GreaterThan(0f));
            Assert.That(buckleSystem.TryBuckle(rider, rider, seat), Is.True);

            foreach (var angle in new[] { 0.0, 90.0, 180.0, 270.0, 0.0 })
            {
                var rotation = Angle.FromDegrees(angle);
                transforms.SetLocalRotation(seat, rotation);

                var expected = rotation.RotateVec(strap.BuckleOffset) + raise;
                var actual = transforms.GetWorldPosition(rider) - transforms.GetWorldPosition(seat);

                Assert.Multiple(() =>
                {
                    Assert.That(buckle.Buckled, Is.True, $"unbuckled at {angle} degrees");
                    Assert.That(Vector2.Distance(actual, expected), Is.LessThan(0.001f),
                        $"at {angle} degrees: sitter at {actual}, expected {expected}");
                });
            }

            buckleSystem.Unbuckle((rider, buckle), rider);
            Assert.That(buckle.Buckled, Is.False);
            var after = transforms.GetWorldPosition(rider) - transforms.GetWorldPosition(seat);
            Assert.That(after.Y, Is.LessThan(raise.Y / 2f), "the raise must not stay after unbuckling");
        });

        await pair.CleanReturnAsync();
    }
}
