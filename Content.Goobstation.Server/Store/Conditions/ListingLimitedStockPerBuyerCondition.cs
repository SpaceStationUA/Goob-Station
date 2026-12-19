using Content.Goobstation.Shared.Store;
using Content.Shared.Mind;
using Content.Shared.Store;

namespace Content.Goobstation.Server.Store.Conditions;

/// <summary>
/// Only allows a listing to be purchased a certain amount of times per individual buyer,
/// as opposed to <see cref="Content.Server.Store.Conditions.ListingLimitedStockCondition"/>
/// which limits the total across the whole store.
/// Useful for shared stores (e.g. gang lockers) where each member should still get their own copy.
/// </summary>
public sealed partial class ListingLimitedStockPerBuyerCondition : ListingCondition
{
    /// <summary>
    /// How many times each buyer may purchase this listing.
    /// </summary>
    [DataField("stock")]
    public int Stock = 1;

    public override bool Condition(ListingConditionArgs args)
    {
        var ent = args.EntityManager;

        // Pirate: StoreSystem normally passes the mind itself via GetBuyerMind.
        var mindId = args.Buyer;
        if (!ent.HasComponent<MindComponent>(mindId) &&
            !ent.System<SharedMindSystem>().TryGetMind(args.Buyer, out mindId, out _))
            return true;

        if (!ent.TryGetComponent<StorePurchaseRecordComponent>(mindId, out var record))
            return true;

        return record.Purchases.GetValueOrDefault(args.Listing.ID) < Stock;
    }
}
