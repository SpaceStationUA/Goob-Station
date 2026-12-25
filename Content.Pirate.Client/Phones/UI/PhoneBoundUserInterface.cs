// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Phones.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Pirate.Client.Phones.UI;

public sealed partial class PhoneBoundUserInterface : BoundUserInterface
{
    private PhoneMenu? _menu;
    private int? _selectedListing;

    public PhoneBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<PhoneMenu>();

        _menu.OnKeypadButtonPressed += i =>
        {
            var current = _menu.DialNumber.Text ?? string.Empty;

            if (current.Length >= 5)
                return;

            _selectedListing = null;
            _menu.DialNumber.Text = current + i;

            SendPredictedMessage(new PhoneKeypadMessage(i));
        };
        _menu.OnEnterButtonPressed += () => SendPredictedMessage(new PhoneDialedMessage());
        _menu.OnClearButtonPressed += () =>
        {
            _selectedListing = null;
            SendPredictedMessage(new PhoneKeypadClearMessage());
            _menu.DialNumber.Text = string.Empty;
        };

        _menu.OnPhoneBookButtonPressed += i =>
        {
            _selectedListing = i;
            SendPredictedMessage(new PhoneBookPressedMessage(i));
            _menu.DialNumber.Text = i.ToString();
        };
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        if (_menu == null || state is not PhoneBuiState s)
            return;

        Refresh(s);
    }

    private void Refresh(PhoneBuiState state)
    {
        if (_menu == null)
            return;

        if (_selectedListing is { } number && !state.Phones.Exists(p => p.Number == number))
        {
            _selectedListing = null;
            _menu.DialNumber.Text = string.Empty;
        }

        _menu.ClearPhoneBook();

        foreach (var phone in state.Phones)
        {
            _menu.AddPhoneBookLabel(
                phone.Name,
                phone.Category,
                phone.Number
            );
        }
    }
}
