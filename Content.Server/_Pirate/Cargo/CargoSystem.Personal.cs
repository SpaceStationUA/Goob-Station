// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Pirates;
using Content.Server.Cargo.Components;
using Content.Server.Mind;
using Content.Server._Pirate.Banking;
using Content.Shared._Pirate.Banking;
using Content.Shared._Pirate.Cargo;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Database;
using Content.Shared.IdentityManagement;
using Content.Shared.Station.Components;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem
{
    [Dependency] private readonly BankCardSystem _personalBank = default!;
    [Dependency] private readonly MindSystem _buyerMind = default!;

    // Frontier-style direct purchase, settled against the buyer's Pirate account for this shift.
    private void OnPersonalOrder(EntityUid uid, CargoOrderConsoleComponent console, PersonalCargoOrderMessage args)
    {
        var buyer = args.Actor;
        if (!buyer.Valid || !_protoMan.TryIndex(args.Product, out var product) ||
            !PersonalCargoOrderMessage.IsAvailable(product) ||
            !console.AllowedGroups.Contains(product.Group) ||
            !GetAvailableProducts((uid, console)).Contains(args.Product))
            return;

        void Deny(string key)
        {
            ConsolePopup(buyer, Loc.GetString(key));
            PlayDenySound(uid, console);
        }

        if (_station.GetOwningStation(uid) is not { } station ||
            !TryComp<StationBankAccountComponent>(station, out var bank) ||
            !TryComp<StationDataComponent>(station, out var data) ||
            !TryGetOrderDatabase(station, out var database))
        {
            Deny("cargo-console-station-not-found");
            return;
        }

        if (!_buyerMind.TryGetMind(buyer, out var mind, out _) ||
            _personalBank.GetPersonalAccount(mind) is not { } account || account.Arrested)
        {
            Deny("pirate-cargo-personal-unavailable");
            return;
        }

        var siphons = EntityQueryEnumerator<ResourceSiphonComponent>();
        while (siphons.MoveNext(out var siphon))
        {
            if (siphon.Active)
            {
                Deny("console-block-something");
                return;
            }
        }

        if (GetOutstandingOrderCount((station, database), bank.PrimaryAccount) >= database.Capacity)
        {
            Deny("cargo-console-too-many");
            return;
        }

        var cost = product.Cost;
        if (!_personalBank.TryChangeBalance(account.AccountId, -cost, BankTransactionType.Purchase, product.Name))
        {
            ConsolePopup(buyer, Loc.GetString("cargo-console-insufficient-funds", ("cost", cost)));
            PlayDenySound(uid, console);
            return;
        }

        var requester = Identity.Name(buyer, EntityManager);
        var order = new CargoOrderData(GenerateOrderId(database), product.Product, product.Name, cost, 1,
            requester, Loc.GetString("pirate-cargo-personal-reason"), bank.PrimaryAccount, product.Cooldown)
        {
            Approved = true,
        };
        order.SetApproverData(requester);
        var ev = new FulfillCargoOrderEvent((station, data), order, (uid, console));
        RaiseLocalEvent(ref ev);
        var destination = ev.Handled
            ? ev.FulfillmentEntity
            : TryFulfillOrder((station, data), order.Account, order, database);

        if (destination == null)
        {
            _personalBank.TryChangeBalance(account.AccountId, cost, BankTransactionType.Deposit, product.Name);
            Deny("cargo-console-unfulfilled");
            return;
        }

        UpdateBankAccount((station, bank), cost / 10, bank.PrimaryAccount);
        _audio.PlayPvs(ApproveSound, uid);
        var receipt = Loc.GetString("pirate-cargo-personal-receipt",
            ("buyer", requester), ("item", product.Name), ("cost", cost), ("place", Name(destination.Value)));
        ConsolePopup(buyer, receipt);
        _radio.SendRadioMessage(uid, receipt, CargoOrderConsoleComponent.BaseAnnouncementChannel, uid);
        _adminLogger.Add(LogType.Action, LogImpact.Low,
            $"{ToPrettyString(buyer):user} paid {cost} for personal cargo order {order.OrderId} ({order.ProductId})");
    }
}
