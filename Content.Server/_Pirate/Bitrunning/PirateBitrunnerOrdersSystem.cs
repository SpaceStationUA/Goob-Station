// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Server.Station.Systems;
using Content.Shared._DV.VendingMachines;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Station.Components;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateBitrunnerOrdersSystem : EntitySystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly PirateBitrunnerPointsSystem _points = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    private static readonly ProtoId<CargoAccountPrototype> Cargo = "Cargo";

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<PirateBitrunnerPointsVendorComponent>(VendingMachineUiKey.Key, subs =>
            subs.Event<PirateBitrunnerCargoOrderMessage>(OnOrder));
    }

    private void OnOrder(Entity<PirateBitrunnerPointsVendorComponent> ent, ref PirateBitrunnerCargoOrderMessage args)
    {
        var user = args.Actor;
        if (!TryComp<ShopVendorComponent>(ent.Owner, out var shop) || shop.Broken || shop.Ejecting != null ||
            !this.IsPowered(ent.Owner, EntityManager) || !_access.IsAllowed(user, ent.Owner) ||
            !_points.TryGetAccount(user, out var account))
            return;

        var listings = _proto.Index(shop.Pack).Listings;
        if (args.Index < 0 || args.Index >= listings.Count)
            return;

        var listing = listings[args.Index];
        var price = PirateBitrunnerCargoOrderMessage.Price(listing.Cost);
        if (_timing.CurTime < ent.Comp.NextOrder || _timing.CurTime < ent.Comp.NextDispatch)
            return;

        // Even a failed dispatch can scan all the trade station pallets.
        ent.Comp.NextDispatch = _timing.CurTime + TimeSpan.FromSeconds(1);
        if (account.Comp.Balance < price || !TryDispatch(ent.Owner, user, listing.Id))
        {
            _popup.PopupEntity(Loc.GetString("pirate-bitrunner-order-failed"), ent.Owner, user);
            return;
        }

        _points.Charge(ent, account, price);
        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-order-sent", ("cost", price)), ent.Owner, user);
    }

    private bool TryDispatch(EntityUid vendor, EntityUid user, EntProtoId product)
    {
        if (_station.GetOwningStation(vendor) is not { } station ||
            !TryComp<StationCargoOrderDatabaseComponent>(station, out var db) ||
            !TryComp<StationDataComponent>(station, out var data) ||
            !db.Orders.ContainsKey(Cargo) || _cargo.GetOutstandingOrderCount((station, db), Cargo) >= db.Capacity)
            return false;

        // The normal cargo gift route dispatches to a free trade pallet without charging the station.
        var delivered = _cargo.AddAndApproveOrder(station, product, _proto.Index(product).Name, 0, 1,
            MetaData(user).EntityName, Loc.GetString("pirate-bitrunner-order-reason"), MetaData(vendor).EntityName,
            db, Cargo, (station, data));
        // Dispatch leaves its entry in the approval queue even when no pad was available.
        _cargo.RemoveOrder(station, Cargo, db.NumOrdersCreated, db);
        return delivered;
    }
}
