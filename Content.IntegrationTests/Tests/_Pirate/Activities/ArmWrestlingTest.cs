// SPDX-License-Identifier: MIT

using System;
using System.Numerics;
using Content.Shared._Pirate.ArmWrestling;
using Content.Shared.ActionBlocker;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Activities;

[TestFixture]
public sealed class ArmWrestlingTest
{
    [Test]
    public async Task OpponentsMatchDirectionsAndRegainMovementWhenTableIsRemoved()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true, InLobby = true, DummyTicker = false, Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var partner = await server.AddDummySession("ArmWrestlingPartner");
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var blocker = server.System<ActionBlockerSystem>();
            var bindings = server.System<SharedInputSystem>().BindRegistry;
            var center = map.GridCoords.Offset(new Vector2(0.5f));
            var table = em.SpawnAttachedTo("ArmWrestlingTable", center);
            var match = em.GetComponent<ArmWrestlingTableComponent>(table);
            var west = em.SpawnAttachedTo("MobHuman", center.Offset(-Vector2.UnitX));
            var east = em.SpawnAttachedTo("MobHuman", center.Offset(Vector2.UnitX));
            server.PlayerMan.SetAttachedEntity(pair.Player!, west);
            server.PlayerMan.SetAttachedEntity(partner, east);

            em.EventBus.RaiseLocalEvent(table, new InteractHandEvent(west, table));
            Assert.That(blocker.CanMove(west), Is.False);
            Assert.That(match.RoundStart, Is.Null);
            em.EventBus.RaiseLocalEvent(table, new InteractHandEvent(east, table));
            Assert.That(blocker.CanMove(east), Is.False);
            Assert.That(match.Round, Is.EqualTo(1));
            var sequence = SharedArmWrestlingSystem.Sequence(match);
            Assert.That(sequence, Has.Length.EqualTo(4));

            void Press(Direction direction)
            {
                var key = direction switch
                {
                    Direction.West => EngineKeyFunctions.MoveLeft,
                    Direction.East => EngineKeyFunctions.MoveRight,
                    Direction.South => EngineKeyFunctions.MoveDown,
                    _ => EngineKeyFunctions.MoveUp,
                };
                var message = new ClientFullInputCmdMessage(server.Timing.CurTick, 0, default) { State = BoundKeyState.Down };
                foreach (var handler in bindings.GetHandlers(key))
                    handler.HandleCmdMessage(em, pair.Player, message);
            }

            Press(sequence[0]);
            Assert.That(match.Sides[0].Progress, Is.Zero, "Ignore input during the countdown.");
            match.RoundStart = server.Timing.CurTime - TimeSpan.FromSeconds(1);
            Press(sequence[0]);
            Assert.That(match.Sides[0].Progress, Is.EqualTo(1));
            Press(sequence[1] == Direction.North ? Direction.South : Direction.North);
            Assert.That(match.Sides[0].Progress, Is.Zero);
            Assert.That(match.Sides[0].Fumbles, Is.EqualTo(1));
            foreach (var direction in sequence)
                Press(direction);

            Assert.That(match.Sides[0].Finished, Is.Not.Null);
            Assert.That(match.Sides[1].Progress, Is.Zero);
            em.DeleteEntity(table);
            foreach (var user in new[] { west, east })
            {
                Assert.That(em.HasComponent<ArmWrestlerComponent>(user), Is.False);
                Assert.That(blocker.CanMove(user), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }
}
