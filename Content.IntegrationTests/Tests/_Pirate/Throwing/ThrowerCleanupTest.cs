// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Trauma.Throwing;
using Content.Shared.Throwing;
using Robust.Shared.GameObjects;
using PredictionState = Content.Shared._Trauma.Throwing.PredictedThrownItemComponent.PredictedThrownItemComponent_AutoState;
using ThrowState = Content.Shared.Throwing.ThrownItemComponent.ThrownItemComponent_AutoState;

namespace Content.IntegrationTests.Tests._Pirate.Throwing;

[TestFixture]
public sealed class ThrowerCleanupTest
{
    [Test]
    public async Task ThrownItemCanOutliveItsThrower()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var thrower = em.SpawnEntity(null, map.GridCoords);
            var item = em.SpawnEntity("Pen", map.GridCoords);
            server.System<ThrowingSystem>().TryThrow(item, Vector2.UnitX, user: thrower);

            ThrowState ReadThrow() => (ThrowState) em.GetComponentState(em.EventBus, em.GetComponent<ThrownItemComponent>(item), null, default)!;
            PredictionState ReadPrediction() => (PredictionState) em.GetComponentState(em.EventBus, em.GetComponent<PredictedThrownItemComponent>(item), null, default)!;

            Assert.That(ReadThrow().Thrower, Is.EqualTo(em.GetNetEntity(thrower)));
            Assert.That(ReadPrediction().Thrower, Is.EqualTo(em.GetNetEntity(thrower)));

            em.DeleteEntity(thrower);
            Assert.That(ReadThrow().Thrower, Is.Null);
            Assert.That(ReadPrediction().Thrower, Is.Null);
            em.DeleteEntity(item);
        });
        await pair.CleanReturnAsync();
    }
}
