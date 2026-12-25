// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Bitrunning;
using Content.Server.Power.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Components;
using Content.Shared.Power;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class QuantumConsoleTest
{
    [Test]
    public async Task DomainHasOneOwnerAndBroadcastIsReadOnly()
    {
        // Use the real ticker so the pool resets the cooldown and synchronizes both peers between rounds.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var ui = server.System<SharedUserInterfaceSystem>();
            var running = server.System<PirateBitrunningSystem>();
            const PirateQuantumConsoleUiKey key = PirateQuantumConsoleUiKey.Key;

            EntityUid Machine(string prototype, int x, int y = 0)
            {
                server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(x, y), map.Tile.Tile);
                var uid = em.SpawnAttachedTo(prototype, new EntityCoordinates(map.Grid.Owner, x + 0.5f, y + 0.5f));
                var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
                power.NeedsPower = false;
                power.Powered = true;
                return uid;
            }

            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var relay = Machine("PirateQuantumServer", 0);
            var online = new PowerChangedEvent(true, 1);
            em.EventBus.RaiseLocalEvent(relay, ref online);
            var first = Machine("PirateQuantumConsole", 1);
            var second = Machine("PirateQuantumConsole", -1);
            var monitor = Machine("PirateHostMonitor", 0, 1);
            var remote = Machine("PirateQuantumConsole", 2);
            Assert.That(em.GetComponent<PirateQuantumConsoleComponent>(remote).Server, Is.Null);

            void Send<T>(EntityUid uid, T message) where T : BoundUserInterfaceMessage
            {
                message.Actor = user;
                message.UiKey = key;
                em.EventBus.RaiseLocalEvent(uid, message);
            }

            PirateQuantumConsoleState State(EntityUid uid)
            {
                Assert.That(ui.TryGetUiState<PirateQuantumConsoleState>(uid, key, out var state), Is.True);
                return state!;
            }

            ui.OpenUi(first, key, user);
            Assert.That(ui.IsUiOpen(first, key, user), Is.False, "An operator needs cargo access.");
            foreach (var uid in new[] { first, second })
            {
                em.RemoveComponent<AccessReaderComponent>(uid);
                ui.OpenUi(uid, key, user);
            }
            ui.OpenUi(monitor, key, user);
            Assert.That(State(monitor).Monitor, Is.True);

            Send(first, new PirateQuantumConsoleSetDomainMessage("xeno_nest"));
            Assert.That(running.ActiveConsole, Is.Null, "The console has no stars yet.");
            Send(monitor, new PirateQuantumConsoleSetDomainMessage("gondola_asteroid"));
            Assert.That(running.ActiveConsole, Is.Null);
            Send(first, new PirateQuantumConsoleSetDomainMessage("gondola_asteroid"));
            Assert.That(running.ActiveConsole, Is.EqualTo(first));
            Assert.That(State(second).Busy, Is.True);
            Assert.That(State(monitor).ActiveDomain, Is.Null);

            Send(first, new PirateQuantumConsoleBroadcastMessage(true));
            Send(first, new PirateQuantumConsoleBroadcastMessage(true));
            Assert.That(State(monitor).ActiveDomain, Is.EqualTo("gondola_asteroid"));
            Send(first, new PirateQuantumConsoleBroadcastMessage(false));
            Assert.That(State(monitor).ActiveDomain, Is.EqualTo("gondola_asteroid"), "Active broadcast cooldown");
            em.GetComponent<PirateQuantumConsoleComponent>(first).NextBroadcast = TimeSpan.Zero;
            Send(first, new PirateQuantumConsoleBroadcastMessage(false));
            Assert.That(State(monitor).ActiveDomain, Is.Null);

            em.GetComponent<PirateQuantumServerComponent>(relay).Stars = 1;
            em.EventBus.RaiseEvent(EventSource.Local, new PirateQuantumConsoleUpdateEvent());
            Assert.That(State(first).Stars, Is.EqualTo(1));
            Assert.That(State(second).Stars, Is.EqualTo(1));
            Assert.That(State(monitor).Stars, Is.Zero);
            Send(second, new PirateQuantumConsoleRandomizeMessage());
            Send(second, new PirateQuantumConsoleSetDomainMessage("gondola_asteroid"));
            Send(second, new PirateQuantumConsoleStopDomainMessage());
            Send(monitor, new PirateQuantumConsoleStopDomainMessage());
            Assert.That(running.ActiveConsole, Is.EqualTo(first));
            Assert.That(em.GetComponent<PirateQuantumConsoleComponent>(second).ActiveDomain, Is.Null);

            // Keep a client connected while the operator tries to stop the active server.
            var transform = server.System<SharedTransformSystem>();
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 1), map.Tile.Tile);
            transform.SetCoordinates(user, new EntityCoordinates(map.Grid.Owner, 1.5f, 1.5f));
            var client = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var session = em.AddComponent<PirateBitrunningSessionComponent>(client);
            session.Console = first;
            session.Avatar = client;
            Send(first, new PirateQuantumConsoleStopDomainMessage());
            Assert.That(State(first).ShuttingDown, Is.True);
            ui.CloseUi(first, key, user);
            Assert.That(running.ShuttingDown, Is.False);
            Assert.That(running.ActiveConsole, Is.EqualTo(first));
            em.RemoveComponent<PirateBitrunningSessionComponent>(client);
            ui.OpenUi(first, key, user);

            em.GetComponent<ApcPowerReceiverComponent>(relay).Powered = false;
            var outage = new PowerChangedEvent(false, 0);
            em.EventBus.RaiseLocalEvent(relay, ref outage);
            Assert.That(running.ActiveConsole, Is.Null);
            Assert.That(ui.IsUiOpen(first, key), Is.False);
            Assert.That(ui.IsUiOpen(monitor, key), Is.False);

            Assert.That(running.NextLoad, Is.GreaterThan(TimeSpan.Zero));
        });
        await pair.CleanReturnAsync();
    }
}
