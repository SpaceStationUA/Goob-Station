// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Piping.Components;
using Content.Server.NodeContainer.EntitySystems;
using Content.Server.NodeContainer.Nodes;
using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Atmos;

[TestFixture]
public sealed class InlineRadiatorTest
{
    [Test]
    public async Task ConnectedRadiatorsCoolSharedGasWithoutLosingMoles()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var nodes = server.System<NodeContainerSystem>();
        var em = server.EntMan;
        EntityUid straight = default;
        EntityUid bend = default;
        await server.WaitAssertion(() =>
        {
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(0, 1), map.Tile.Tile);
            straight = em.SpawnEntity("InlineHeatExchanger", map.GridCoords);
            bend = em.SpawnEntity("InlineHeatExchangerBend", map.GridCoords.Offset(new(0, 1)));
        });
        await server.WaitRunTicks(5);

        await server.WaitAssertion(() =>
        {
            Assert.That(nodes.TryGetNode<PipeNode>(straight, "pipe", out var pipe), Is.True);
            Assert.That(nodes.TryGetNode<PipeNode>(bend, "pipe", out var corner), Is.True);
            var air = pipe!.Air;
            Assert.That(corner!.Air, Is.SameAs(air));
            Assert.That(air.Volume, Is.EqualTo(pipe.Volume + corner.Volume));
            air.SetMoles(Gas.Oxygen, 10);
            air.Temperature = 600;
            var update = new AtmosDeviceUpdateEvent(1, null, null);
            em.EventBus.RaiseLocalEvent(straight, ref update);
            var first = air.Temperature;
            Assert.That(first, Is.InRange(300f, 599.999f));
            em.EventBus.RaiseLocalEvent(bend, ref update);
            Assert.That(air.Temperature, Is.LessThan(first));
            Assert.That(air.TotalMoles, Is.EqualTo(10f));
        });

        await pair.CleanReturnAsync();
    }
}
