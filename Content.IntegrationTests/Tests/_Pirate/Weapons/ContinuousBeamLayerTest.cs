// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.ContinuousBeam;
using Content.Shared._Goobstation.Weapons.Ranged;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

[TestFixture]
public sealed class ContinuousBeamLayerTest
{
    [Test]
    public async Task ARedirectedShotTracesFromTheTargetLayer()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var maps = server.System<SharedMapSystem>();
            var beams = server.System<SharedContinuousBeamSystem>();
            var source = maps.CreateMap(out var sourceId);
            var target = maps.CreateMap(out var targetId);

            try
            {
                var gun = em.Spawn("WeaponContinuousBeamDebug", new MapCoordinates(Vector2.Zero, sourceId));
                var beam = em.GetComponent<ContinuousBeamComponent>(gun);
                var start = new Vector2(3, 5);
                var shot = new GunShootOverrideEvent(gun, [], new EntityCoordinates(target, start),
                    new EntityCoordinates(target, start + Vector2.UnitX));
                em.EventBus.RaiseLocalEvent(gun, ref shot);

                Assert.That(shot.Handled, Is.True);
                Assert.That(beams.TryTrace((gun, beam), null, out var trace), Is.True);
                Assert.That(trace.Start.MapId, Is.EqualTo(targetId));
                Assert.That(trace.Start.Position, Is.EqualTo(start + Vector2.UnitX * beam.Offset));

                shot = new GunShootOverrideEvent(gun, [], new EntityCoordinates(source, Vector2.Zero),
                    new EntityCoordinates(source, Vector2.UnitX));
                em.EventBus.RaiseLocalEvent(gun, ref shot);
                Assert.That(beams.TryTrace((gun, beam), null, out trace), Is.True);
                Assert.That(trace.Start.MapId, Is.EqualTo(sourceId));
            }
            finally
            {
                maps.DeleteMap(targetId);
                maps.DeleteMap(sourceId);
            }
        });
        await pair.CleanReturnAsync();
    }
}
