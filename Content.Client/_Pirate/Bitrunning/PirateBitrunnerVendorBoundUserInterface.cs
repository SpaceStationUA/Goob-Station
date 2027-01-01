// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._DV.VendingMachines.UI;
using Content.Shared._DV.VendingMachines;
using Content.Shared._Pirate.Bitrunning;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Bitrunning;

public sealed class PirateBitrunnerVendorBoundUserInterface(EntityUid owner, Enum uiKey)
    : BoundUserInterface(owner, uiKey)
{
    protected override void Open()
    {
        base.Open();
        var window = this.CreateWindow<ShopVendorWindow>();
        window.SetEntity(Owner);
        window.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        var pack = EntMan.GetComponent<ShopVendorComponent>(Owner).Pack;
        var listings = IoCManager.Resolve<IPrototypeManager>().Index(pack).Listings;
        var discounted = listings.ConvertAll(item => item with { Cost = PirateBitrunnerCargoOrderMessage.Price(item.Cost) });
        var cargo = new CheckBox { Text = Loc.GetString("pirate-bitrunner-order-cargo") };
        window.FindControl<BoxContainer>("MainContainer").AddChild(cargo);
        cargo.SetPositionInParent(1);
        cargo.OnToggled += _ => window.Populate(cargo.Pressed ? discounted : listings);
        window.OnItemSelected += index =>
        {
            if (cargo.Pressed)
                SendMessage(new PirateBitrunnerCargoOrderMessage(index));
            else
                SendMessage(new ShopVendorPurchaseMessage(index));
        };
        window.OpenCenteredLeft();
    }
}
