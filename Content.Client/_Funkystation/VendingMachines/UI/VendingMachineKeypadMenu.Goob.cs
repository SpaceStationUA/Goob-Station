using Content.Shared.VendingMachines;

namespace Content.Client._Funkystation.VendingMachines.UI;

public sealed partial class VendingMachineKeypadMenu
{
    public Func<VendingMachineInventoryEntry, int?>? GoobGetPrice;

    // Pirate shares the credit display and return button across both machine types.
    public void GoobSetPricing(bool priced)
    {
        GoobPriceBox.Visible = priced;
        GoobUpdatePriceScreen();
    }

    private void GoobUpdatePriceScreen()
    {
        if (!GoobPriceBox.Visible)
            return;

        if (_bufferLetter is not { } letter || _bufferNumber is not { } number)
        {
            GoobPriceLabel.Text = "---";
            return;
        }

        var index = (letter - 'A') * 10 + number;
        if (index < 0 || index >= _slotInventoryIndices.Count)
        {
            GoobPriceLabel.Text = "---";
            return;
        }

        GoobPriceLabel.Text = GoobGetPrice?.Invoke(_inventory[_slotInventoryIndices[index]]) is > 0 and var price
            ? Loc.GetString("vending-machine-keypad-price-tag", ("price", price))
            : Loc.GetString("vending-machine-keypad-free");
    }
}
