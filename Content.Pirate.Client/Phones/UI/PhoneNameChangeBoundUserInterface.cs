// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Phones.Components;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Pirate.Client.Phones.UI;

public sealed partial class PhoneNameChangeUI : BoundUserInterface
{
    private ChangePhoneName? _menu;

    public PhoneNameChangeUI(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<ChangePhoneName>();
        if (EntMan.TryGetComponent<RotaryPhoneComponent>(Owner, out var phone))
            _menu.ShowSettings(phone.Name ?? string.Empty, phone.Category?.Id);

        _menu.OnTextChanged += i =>
        {
            SendPredictedMessage(new PhoneNameChangedMessage(i));
        };
        _menu.OnCategoryChanged += i =>
        {
            SendPredictedMessage(new PhoneCategoryChangedMessage(i));
        };
    }
}
