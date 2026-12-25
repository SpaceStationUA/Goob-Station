using Content.Shared._Pirate.VendingMachines; // Pirate
using Content.Shared.Tag; // Pirate
using Content.Goobstation.Shared.Economy;
using Content.Server.Cargo.Systems;
using Content.Shared.VendingMachines;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Server.Economy;

public sealed partial class VendingPriceSystem : SharedVendingPriceSystem
{
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private EconomyPaymentSystem _payment = default!;
    [Dependency] private PricingSystem _pricing = default!;
    [Dependency] private TagSystem _tags = default!; // Pirate

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<VendingPriceComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<VendingPriceComponent> ent, ref MapInitEvent args)
    {
        if (!TryComp<VendingMachineComponent>(ent, out var vending)
            || !_proto.TryIndex(vending.PackPrototypeId, out var pack))
            return;

        TryComp<VendingPriceOverrideComponent>(ent, out var overrides); // Pirate
        ent.Comp.Prices.Clear();
        foreach (var id in pack.StartingInventory.Keys)
        {
            if (!_proto.TryIndex(id, out var proto))
                continue;

            if (overrides != null && overrides.Prices.TryGetValue(id, out var special)) // Pirate
            {
                ent.Comp.Prices[id] = special;
                continue;
            }

            var price = (int) Math.Round(_pricing.GetEstimatedPrice(proto) * ent.Comp.Multiplier);
            ent.Comp.Prices[id] = Math.Max(ent.Comp.MinimumPrice, price);
        }

        Dirty(ent);
    }

    protected override bool TryCharge(Entity<VendingPriceComponent> ent, EntityUid user, string item, int price)
    {
        if (_tags.HasTag(user, "IgnoreBalanceChecks")) // Pirate
            return true;

        var name = _proto.TryIndex(item, out var proto) ? proto.Name : item;
        if (!_payment.TryPay(ent, user, price, Loc.GetString("bank-transaction-vending", ("item", name))))
            return false;

        _payment.DepositToTreasury(ent, price);
        return true;
    }
}
