// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Pirate.Shared.Phones;
using Content.Pirate.Shared.Phones.Components;
using Content.Shared.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Map;

namespace Content.Pirate.Server.Phones;

public sealed partial class RotaryPhoneSystem
{
    private bool CanDial(Entity<RotaryPhoneComponent> ent, BoundUserInterfaceMessage message)
    {
        return message.UiKey is PhoneUiKey.Key && ent.Comp.Engaged
            && ent.Comp.ConnectedPlayer == message.Actor && Hands.IsHolding(message.Actor, ent.Owner);
    }

    private void OnPhoneCategoryChanged(Entity<RotaryPhoneComponent> ent, ref PhoneCategoryChangedMessage args)
    {
        if (args.UiKey is not PhoneUiKey.NameChange || !CanConfigure(args.Actor)
            || !_prototypes.HasIndex<PhoneCategoryPrototype>(args.Value))
            return;

        ent.Comp.Category = args.Value;
        Dirty(ent);
    }

    private void OnPhoneNameChanged(Entity<RotaryPhoneComponent> ent, ref PhoneNameChangedMessage args)
    {
        if (args.UiKey is not PhoneUiKey.NameChange || !CanConfigure(args.Actor)
            || args.Value.Length > 32 || args.Value.Any(char.IsControl) || args.Value.Contains('['))
            return;

        var name = args.Value.Trim();
        ent.Comp.Name = name.Length > 0 ? name : null;
        Dirty(ent);
    }

    private void OnOpen(Entity<RotaryPhoneComponent> ent, ref BoundUIOpenedEvent args)
    {
        if (args.UiKey is not PhoneUiKey.Key || !Hands.IsHolding(args.Actor, ent.Owner))
            return;

        RefreshPhoneBook(ent);
    }

    private void RefreshPhoneBook(Entity<RotaryPhoneComponent> ent)
    {
        var data = new List<PhoneData>();
        foreach (var (number, id) in _numbers)
        {
            if (TryGetListing(id, out var phone) && phone.Category is { } category)
                data.Add(new PhoneData(phone.Name ?? Loc.GetString("phone-number-unknown"), category, number));
        }

        Ui.SetUiState(ent.Owner, PhoneUiKey.Key, new PhoneBuiState(data));
    }

    private bool TryGetListing(EntityUid id, out RotaryPhoneComponent phone)
    {
        if (TryComp<RotaryPhoneComponent>(id, out var component)
            && component.ConnectedPhoneStand != null && Transform(id).MapID != MapId.Nullspace
            && component.Category is { } category && !_prototypes.Index(category).HideInPhonebook)
        {
            phone = component;
            return true;
        }

        phone = default!;
        return false;
    }

    private void OnClose(Entity<RotaryPhoneComponent> ent, ref BoundUIClosedEvent args)
    {
        if (args.UiKey is PhoneUiKey.Key && args.Actor == ent.Comp.ConnectedPlayer)
            ClearNumber(ent);
    }

    private void OnPhoneBookButtonPressed(Entity<RotaryPhoneComponent> ent, ref PhoneBookPressedMessage args)
    {
        if (!CanDial(ent, args))
            return;

        if (!_numbers.TryGetValue(args.Value, out var id) || !TryGetListing(id, out _))
        {
            // The listing disappeared while the directory was open. Never call the previous selection.
            ClearNumber(ent);
            RefreshPhoneBook(ent);
            return;
        }

        ent.Comp.DialedNumber = args.Value;
        ent.Comp.Digits = args.Value.ToString().Length;
        Dirty(ent);
    }

    private void OnKeyPadPressed(Entity<RotaryPhoneComponent> ent, ref PhoneKeypadMessage args)
    {
        if (!CanDial(ent, args) || ent.Comp.Digits >= 5 || args.Value is < 0 or > 9)
            return;

        var sound = ent.Comp.KeypadPressSound;
        var opts = AudioHelpers.ShiftSemitone(sound.Params, args.Value - 2).AddVolume(-7f);
        _audio.PlayPvs(sound, ent.Owner, opts.WithMaxDistance(1f));
        ent.Comp.DialedNumber = (ent.Comp.DialedNumber ?? 0) * 10 + args.Value;
        ent.Comp.Digits++;
        Dirty(ent);
    }

    private void OnKeyPadClear(Entity<RotaryPhoneComponent> ent, ref PhoneKeypadClearMessage args)
    {
        if (CanDial(ent, args))
            ClearNumber(ent);
    }

    private void ClearNumber(Entity<RotaryPhoneComponent> ent)
    {
        ent.Comp.DialedNumber = null;
        ent.Comp.Digits = 0;
        Dirty(ent);
    }
}
