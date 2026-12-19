// SPDX-License-Identifier: MIT
// Adapted from Starlight cargo seals (198f0bca38). Only the server adjusts station balances.
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Popups;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Cargo.TamperSeal;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Atmos.Piping.Unary.Components;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.Storage.Components;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Cargo.TamperSeal;

[RegisterComponent]
public sealed partial class CargoSealSettlementComponent : Component
{
    public EntityUid Station;
    public int Value;
    public bool Settled;
}

public sealed class CargoSealSettlementSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly StationSystem _station = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EntityStorageComponent, CargoDeliveryEvent>(OnCrate);
        SubscribeLocalEvent<GasCanisterComponent, CargoDeliveryEvent>(OnCanister);
        SubscribeLocalEvent<CargoSealSettlementComponent, TamperSealOpenedEvent>(OnOpened);
        SubscribeLocalEvent<CargoSealSettlementComponent, TamperSealDestroyedEvent>(OnDestroyed);
    }

    private void OnCrate(Entity<EntityStorageComponent> ent, ref CargoDeliveryEvent args)
    {
        if (!ent.Comp.Open)
            Seal(ent.Owner, args);
    }

    private void OnCanister(Entity<GasCanisterComponent> ent, ref CargoDeliveryEvent args)
        => Seal(ent.Owner, args);

    private void Seal(EntityUid uid, CargoDeliveryEvent args)
    {
        var account = args.Order.Account;
        if (account == "Cargo" || args.Order.Price <= 0 || HasComp<TamperSealComponent>(uid)
            || !_proto.TryIndex<CargoAccountPrototype>(account, out var recipient))
            return;

        EnsureComp<AppearanceComponent>(uid);
        var seal = EnsureComp<TamperSealComponent>(uid);
        seal.Recipient = account;
        seal.OrderId = args.Order.OrderId;
        seal.RecipientName = recipient.Name;
        seal.RecipientExamineColor = recipient.Color;
        seal.Color = Color.FromHex(account.Id switch
        {
            "Engineering" => "#ffff00",
            "Medical" => "#00ffff",
            "Science" => "#ff73ff",
            "Security" => "#e63c3c",
            _ => "#5eff00",
        });
        seal.RequiredAccess = account.Id == "Science" ? "Research" : account.Id;
        Dirty(uid, seal);

        // A telepad provides a seal but no courier payment.
        if (!args.Courier)
            return;
        var settlement = EnsureComp<CargoSealSettlementComponent>(uid);
        settlement.Station = args.Station;
        settlement.Value = args.Order.Price;
    }

    public static int Amount(int price, float multiplier, bool roundUp)
    {
        if (price <= 0 || !float.IsFinite(multiplier) || multiplier <= 0f)
            return 0;

        var amount = (decimal) MathF.Min(multiplier, 1f) * price;
        return (int) (roundUp ? Math.Ceiling(amount) : Math.Floor(amount));
    }

    private void OnOpened(Entity<CargoSealSettlementComponent> ent, ref TamperSealOpenedEvent args)
    {
        var payment = ent.Comp;
        if (payment.Settled || !args.Seal.Opened || args.Seal.Destroyed)
            return;

        payment.Settled = true;
        var reward = Amount(payment.Value, _cfg.GetCVar(PirateVars.TamperSealRewardMultiplier), false);
        if (reward == 0 || _station.GetOwningStation(ent.Owner) != payment.Station
            || HasComp<TradeStationComponent>(Transform(ent).GridUid) || HasComp<CargoShuttleComponent>(Transform(ent).GridUid)
            || _cargo.GetBalanceFromAccount(payment.Station, args.Seal.Deliverer) > int.MaxValue - reward
            || !_cargo.TryAdjustBankAccount(payment.Station, args.Seal.Deliverer, reward))
            return;

        args.PlaySound = false;
        args.ShowPopup = false;
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Cargo/ping.ogg"), ent.Owner);
        _popup.PopupEntity(Loc.GetString("tamper-seal-popup-unseal-end-reward", ("reward", reward)), ent.Owner);
    }

    private void OnDestroyed(Entity<CargoSealSettlementComponent> ent, ref TamperSealDestroyedEvent args)
    {
        var payment = ent.Comp;
        if (payment.Settled || !args.Seal.Destroyed)
            return;

        payment.Settled = true;
        var fine = Amount(payment.Value, _cfg.GetCVar(PirateVars.TamperSealPenaltyMultiplier), true);
        var refund = Amount(payment.Value, _cfg.GetCVar(PirateVars.TamperSealRefundMultiplier), true);
        if ((fine == 0 && refund == 0) || !TryComp<StationBankAccountComponent>(payment.Station, out var bank)
            || !_cargo.GetAccounts((payment.Station, bank)).ContainsKey(args.Seal.Recipient))
            return;

        var balance = _cargo.GetBalanceFromAccount((payment.Station, bank), args.Seal.Deliverer);
        if (balance < fine)
            return;
        if (balance - fine < refund || _cargo.GetBalanceFromAccount((payment.Station, bank), args.Seal.Recipient) > int.MaxValue - refund)
            refund = 0;
        if (!_cargo.TryAdjustBankAccount((payment.Station, bank), args.Seal.Deliverer, -fine - refund))
            return;

        if (refund > 0)
            _cargo.TryAdjustBankAccount((payment.Station, bank), args.Seal.Recipient, refund);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/Cargo/buzz_sigh.ogg"), ent.Owner);
    }
}
