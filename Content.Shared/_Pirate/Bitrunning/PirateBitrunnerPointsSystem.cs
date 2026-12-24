// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._DV.VendingMachines;
using Content.Shared._Pirate.Access.Systems;
using Content.Shared.Access.Systems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunnerPointsVendorComponent : Component;

// The ID gives access to the personal balance. Replacing a card must not lose or transfer the pilot's points.
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PirateBitrunnerPointsComponent : Component
{
    [DataField, AutoNetworkedField]
    public uint Balance;
}

public sealed class PirateBitrunnerPointsSystem : EntitySystem
{
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedIdCardSystem _idCards = default!;
    [Dependency] private readonly SharedSubdermalIdCardSystem _implants = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;

    // Nova multiplies the base reward by 1.5 before each connected netpod credits 100 points per star.
    public const int PointsPerStar = 150;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunnerPointsVendorComponent, ShopVendorBalanceEvent>(OnBalance);
        SubscribeLocalEvent<PirateBitrunnerPointsVendorComponent, ShopVendorPurchaseEvent>(OnPurchase);
    }

    public bool Award(EntityUid user, int stars)
    {
        if (stars <= 0 || !TryGetPilot(user, out var pilot))
            return false;

        var account = EnsureComp<PirateBitrunnerPointsComponent>(pilot);
        account.Balance += (uint) (stars * PointsPerStar);
        Dirty(pilot, account);
        return true;
    }

    private void OnBalance(Entity<PirateBitrunnerPointsVendorComponent> ent, ref ShopVendorBalanceEvent args)
    {
        if (TryGetPilot(args.User, out var pilot) && TryComp<PirateBitrunnerPointsComponent>(pilot, out var account))
            args.Balance = account.Balance;
    }

    private void OnPurchase(Entity<PirateBitrunnerPointsVendorComponent> ent, ref ShopVendorPurchaseEvent args)
    {
        if (args.Paid || !TryGetPilot(args.User, out var pilot) ||
            !TryComp<PirateBitrunnerPointsComponent>(pilot, out var account) || account.Balance < args.Cost)
            return;

        account.Balance -= args.Cost;
        Dirty(pilot, account);
        args.Paid = true;
    }

    private bool TryGetPilot(EntityUid user, out EntityUid pilot)
    {
        if (!_mind.TryGetMind(user, out pilot, out var mind) || mind.OwnedEntity != user)
            return false;

        // TryFindIdCard prioritizes the active hand. An ID held in hand is not the operator's worn ID.
        return _inventory.TryGetSlotEntity(user, "id", out var item) && _idCards.TryGetIdCard(item.Value, out _) ||
               _implants.TryGetIdCard(user, out _);
    }
}
