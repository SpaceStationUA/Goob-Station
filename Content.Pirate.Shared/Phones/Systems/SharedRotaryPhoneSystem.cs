// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Trauma-Station/Trauma-Station@855662c67c7839aea11034ed3354e6712130604d.

using Content.Pirate.Shared.Phones.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Examine;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Pulling.Events;
using Content.Shared.Tools;
using Content.Shared.Tools.Systems;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.Phones.Systems;

public abstract partial class SharedRotaryPhoneSystem : EntitySystem
{
    private static readonly ProtoId<ToolQualityPrototype> ScrewingQuality = "Screwing";
    [Dependency] protected readonly SharedHandsSystem Hands = default!;
    [Dependency] protected readonly SharedPopupSystem Popup = default!;
    [Dependency] protected readonly SharedUserInterfaceSystem Ui = default!;
    [Dependency] private readonly SharedToolSystem _tool = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RotaryPhoneComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<RotaryPhoneComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<RotaryPhoneComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<RotaryPhoneComponent, ContainerGettingInsertedAttemptEvent>(OnInsertAttemptContainer);
        SubscribeLocalEvent<RotaryPhoneComponent, BeingPulledAttemptEvent>(OnPulled);
        SubscribeLocalEvent<RotaryPhoneHolderComponent, ExaminedEvent>(OnExamineHolder);
        SubscribeLocalEvent<RotaryPhoneHolderComponent, ItemSlotInsertAttemptEvent>(OnInsertAttempt);
    }

    private void OnPulled(Entity<RotaryPhoneComponent> ent, ref BeingPulledAttemptEvent args)
    {
        args.Cancel();
    }

    private void OnInsertAttemptContainer(Entity<RotaryPhoneComponent> ent, ref ContainerGettingInsertedAttemptEvent args)
    {
        if (TryComp<RotaryPhoneHolderComponent>(args.Container.Owner, out var holder)
            && (holder.ConnectedPhone == null || holder.ConnectedPhone == ent.Owner)
            && (ent.Comp.ConnectedPhoneStand == null || ent.Comp.ConnectedPhoneStand == args.Container.Owner))
            return;

        if (!Hands.TryGetHand(args.Container.Owner, args.Container.ID, out _))
            args.Cancel();
    }

    private void OnInsertAttempt(Entity<RotaryPhoneHolderComponent> ent, ref ItemSlotInsertAttemptEvent args)
    {
        if (ent.Comp.ConnectedPhone != null && args.Item != ent.Comp.ConnectedPhone)
            args.Cancelled = true;
    }

    protected bool CanConfigure(EntityUid user)
    {
        return Hands.TryGetActiveItem(user, out var tool) && _tool.HasQuality(tool.Value, ScrewingQuality);
    }

    private void OnInteract(Entity<RotaryPhoneComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !CanConfigure(args.User))
            return;

        args.Handled = true;
        Ui.OpenUi(ent.Owner, PhoneUiKey.NameChange, args.User);
    }

    private void OnExamine(Entity<RotaryPhoneComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.PhoneNumber is { } number)
            args.PushMarkup(Loc.GetString("phone-number-description", ("number", number.ToString())));
    }

    private void OnExamineHolder(Entity<RotaryPhoneHolderComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.PhoneNumber is { } number)
            args.PushMarkup(Loc.GetString("phone-number-description", ("number", number.ToString())));
    }

    private void OnGetVerbs(Entity<RotaryPhoneComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanComplexInteract || !args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("phone-speakerphone"),
            Message = Loc.GetString("phone-speakerphone-message"),
            Act = () =>
            {
                ent.Comp.SpeakerPhone = !ent.Comp.SpeakerPhone;
                Dirty(ent);
                var state = Loc.GetString(ent.Comp.SpeakerPhone ? "handheld-radio-component-on-state" : "handheld-radio-component-off-state");
                Popup.PopupEntity(Loc.GetString("phone-speakerphone-onoff", ("status", state)), ent.Owner, user);
            },
        });
    }
}
