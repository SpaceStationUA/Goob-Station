// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6, adapted to Pirate's linked receivers and multiple decks.
using Content.Goobstation.Common.Economy;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;
using Content.Shared.DeviceLinking;
using Content.Shared.Examine;
using Content.Shared.Station.Components;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem
{
    private void OnPadExamined(Entity<CargoTelepadComponent> pad, ref ExaminedEvent args)
        => args.PushText(Loc.GetString("pirate-cargo-pad-number", ("number", GetNetEntity(pad).ToString())));

    public Dictionary<NetEntity, string> GetDestinations(EntityUid console, EntityUid station)
    {
        var destinations = new Dictionary<NetEntity, string>();
        if (!TryComp<StationDataComponent>(station, out var data))
            return destinations;

        foreach (var grid in data.Grids)
        {
            if (_tradeQuery.HasComponent(grid) && !TerminatingOrDeleted(grid))
                destinations[GetNetEntity(grid)] = MetaData(grid).EntityName;
        }

        var pads = EntityQueryEnumerator<CargoTelepadComponent>();
        while (pads.MoveNext(out var pad, out _))
        {
            if (!CanDeliverTo(console, station, pad))
                continue;

            var deck = CompOrNull<CEZLinkedGridComponent>(Transform(pad).GridUid)?.Depth ?? 0;
            destinations[GetNetEntity(pad)] = Loc.GetString("pirate-cargo-pad",
                ("name", MetaData(pad).EntityName), ("deck", deck), ("number", GetNetEntity(pad).ToString()));
        }

        return destinations;
    }

    public bool CanDeliverTo(EntityUid console, EntityUid station, EntityUid destination)
    {
        if (TerminatingOrDeleted(destination) || _station.GetOwningStation(console) != station)
            return false;

        if (_tradeQuery.HasComponent(destination))
            return _station.GetOwningStation(destination) == station;

        return TryComp<CargoTelepadComponent>(destination, out var pad)
            && (pad.CurrentOrders.Count == 0 || pad.DispatchConsole == console && pad.DispatchStation == station)
            // The dispatch animation must not drop the operator's selected receiver.
            && pad.CurrentState is CargoTelepadState.Idle or CargoTelepadState.Teleporting
            && this.IsPowered(destination, EntityManager)
            && HasDeliveryLink(console, station, destination);
    }

    private bool IsOriginalLink(Entity<CargoTelepadComponent> pad)
        => pad.Comp.DispatchStation is { } station && pad.Comp.DispatchConsole is { } console
            && !TerminatingOrDeleted(console) && _station.GetOwningStation(console) == station
            && HasDeliveryLink(console, station, pad.Owner);

    private bool HasDeliveryLink(EntityUid console, EntityUid station, EntityUid pad)
        => Transform(pad).Anchored && _station.GetOwningStation(pad) == station
            && TryComp<DeviceLinkSourceComponent>(console, out var source) && HasComp<DeviceLinkSinkComponent>(pad)
            && _linker.GetLinks(console, pad, source).Contains(("OrderSender", "OrderReceiver"));

    private int PendingTelepadOrders(EntityUid station, ProtoId<CargoAccountPrototype> account)
    {
        var count = 0;
        var pads = AllEntityQuery<CargoTelepadComponent>();
        while (pads.MoveNext(out _, out var pad))
        {
            if (pad.DispatchStation != station)
                continue;

            foreach (var order in pad.CurrentOrders)
            {
                if (order.Account == account)
                    count += order.OrderQuantity - order.NumDispatched;
            }
        }

        return count;
    }

    private void SettleTelepadOrder(EntityUid station, CargoOrderData order)
    {
        var ev = new CargoOrderPrepaidSettledEvent(order.OrderId, order.Price * order.NumDispatched);
        RaiseLocalEvent(station, ref ev);
    }

    private void RefundPending(CargoTelepadComponent pad)
    {
        if (pad.DispatchStation is not { } station || TerminatingOrDeleted(station)
            || !TryComp<StationBankAccountComponent>(station, out var bank))
            return;

        foreach (var order in pad.CurrentOrders)
        {
            var remaining = order.OrderQuantity - order.NumDispatched;
            if (order.GoobPrepaid)
                SettleTelepadOrder(station, order);
            else if (remaining > 0)
                UpdateBankAccount((station, bank), order.Price * remaining, order.Account);
        }

        pad.CurrentOrders.Clear();
        pad.DispatchStation = null;
        pad.DispatchConsole = null;
        UpdateOrders(station);
    }
}
