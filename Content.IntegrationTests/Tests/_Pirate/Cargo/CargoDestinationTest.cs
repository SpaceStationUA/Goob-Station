// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Power.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Cargo;

[TestFixture]
public sealed class CargoDestinationTest
{
    [Test]
    public async Task OnlyTheSelectedLinkedReceiverQueuesAndUnlinkRefundsOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            var data = em.EnsureComponent<StationDataComponent>(station);
            var bank = em.EnsureComponent<StationBankAccountComponent>(station);
            var database = em.EnsureComponent<StationCargoOrderDatabaseComponent>(station);
            database.Orders["Cargo"] = [];
            database.Orders["Engineering"] = [];
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            var console = em.SpawnAttachedTo("ComputerCargoOrders", map.GridCoords);
            var first = em.SpawnAttachedTo("CargoTelepad", map.GridCoords);
            var second = em.SpawnAttachedTo("CargoTelepad", map.GridCoords);
            em.RemoveComponent<ApcPowerReceiverComponent>(first);
            em.RemoveComponent<ApcPowerReceiverComponent>(second);
            var links = server.System<SharedDeviceLinkSystem>();
            var cargo = server.System<CargoSystem>();
            cargo.Update(0f);
            Assert.That(cargo.CanDeliverTo(console, station, first), Is.False);
            Assert.That(links.ToggleLink(null, console, first, "OrderSender", "OrderReceiver"), Is.True);
            Assert.That(links.ToggleLink(null, console, second, "OrderSender", "OrderReceiver"), Is.True);
            var ui = server.System<SharedUserInterfaceSystem>();
            cargo.Update(0f);
            Assert.That(ui.TryGetUiState<CargoConsoleInterfaceState>(console, CargoConsoleUiKey.Orders, out var linked), Is.True);
            Assert.That(linked!.Destinations, Has.Count.EqualTo(2));
            var destinations = cargo.GetDestinations(console, station);
            Assert.That(destinations, Has.Count.EqualTo(2));
            Assert.That(destinations[em.GetNetEntity(first)], Is.Not.EqualTo(destinations[em.GetNetEntity(second)]));
            Assert.That(cargo.CanDeliverTo(console, first, second), Is.False);

            var before = cargo.GetBalanceFromAccount((station, bank), "Engineering");
            var order = new CargoOrderData(1, "Paper", "Paper", 40, 2, "User", "", "Engineering", 0);
            var dispatch = new FulfillCargoOrderEvent((station, data), order,
                (console, em.GetComponent<CargoOrderConsoleComponent>(console))) { Destination = second };
            em.EventBus.RaiseEvent(EventSource.Local, ref dispatch);
            Assert.That(dispatch.Handled, Is.True);
            Assert.That(dispatch.FulfillmentEntity, Is.EqualTo(second));
            Assert.That(em.GetComponent<CargoTelepadComponent>(first).CurrentOrders, Is.Empty);
            Assert.That(em.GetComponent<CargoTelepadComponent>(second).CurrentOrders, Has.Count.EqualTo(1));
            Assert.That(cargo.GetOutstandingOrderCount((station, database), "Engineering"), Is.EqualTo(2));
            Assert.That(cargo.GetOutstandingOrderCount((station, database), "Cargo"), Is.Zero);
            cargo.UpdateBankAccount((station, bank), -80, "Engineering");
            cargo.Update(6f);
            Assert.That(order.NumDispatched, Is.EqualTo(1));
            Assert.That(cargo.GetOutstandingOrderCount((station, database), "Engineering"), Is.EqualTo(1));
            var pad = em.GetComponent<CargoTelepadComponent>(second);
            Assert.That(pad.CurrentState, Is.EqualTo(CargoTelepadState.Teleporting));
            Assert.That(ui.TryGetUiState<CargoConsoleInterfaceState>(console, CargoConsoleUiKey.Orders, out var dispatching), Is.True);
            Assert.That(dispatching!.Destinations.Keys, Is.EquivalentTo(destinations.Keys));

            // Another request during the animation must not restart the in-flight batch's timer.
            var remainingTime = pad.Accumulator;
            var other = new CargoOrderData(2, "Paper", "Paper", 40, 1, "User", "", "Engineering", 0);
            var next = new FulfillCargoOrderEvent((station, data), other, dispatch.OrderConsole) { Destination = second };
            em.EventBus.RaiseEvent(EventSource.Local, ref next);
            Assert.That(next.Handled, Is.True);
            Assert.That(pad.Accumulator, Is.EqualTo(remainingTime));
            cargo.UpdateBankAccount((station, bank), -40, "Engineering");

            links.ToggleLink(null, console, second, "OrderSender", "OrderReceiver");
            Assert.That(cargo.CanDeliverTo(console, station, second), Is.False);
            var remaining = cargo.GetDestinations(console, station);
            Assert.That(remaining.Keys, Is.EquivalentTo(new[] { em.GetNetEntity(first) }));
            cargo.Update(6f);
            cargo.Update(6f);
            Assert.That(order.NumDispatched, Is.EqualTo(1));
            Assert.That(cargo.GetOutstandingOrderCount((station, database), "Engineering"), Is.Zero);
            Assert.That(cargo.GetBalanceFromAccount((station, bank), "Engineering"), Is.EqualTo(before - 40));
            Assert.That(pad.CurrentOrders, Is.Empty);
            Assert.That(ui.TryGetUiState<CargoConsoleInterfaceState>(console, CargoConsoleUiKey.Orders, out var unlinked), Is.True);
            Assert.That(unlinked!.Destinations.Keys, Is.EquivalentTo(remaining.Keys));

            // When a refund cannot be issued yet, the invalid link still stops dispatch.
            var retry = new FulfillCargoOrderEvent((station, data), order,
                (console, em.GetComponent<CargoOrderConsoleComponent>(console))) { Destination = first };
            em.EventBus.RaiseEvent(EventSource.Local, ref retry);
            Assert.That(retry.Handled, Is.True);
            em.RemoveComponent<StationBankAccountComponent>(station);
            links.ToggleLink(null, console, first, "OrderSender", "OrderReceiver");
            cargo.Update(6f);
            Assert.That(order.NumDispatched, Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
