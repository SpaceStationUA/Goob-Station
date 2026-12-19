// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from Trauma-Station/Trauma-Station@855662c67c7839aea11034ed3354e6712130604d.

using Content.Goobstation.Common.Chat;
using Content.Pirate.Shared.Phones;
using Content.Pirate.Shared.Phones.Components;
using Content.Pirate.Shared.Phones.Systems;
using Content.Server.Chat.Managers;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared.Chat;
using Content.Shared.DeviceLinking;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Radio.Components;
using Content.Shared.Speech;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Pirate.Server.Phones;

public sealed partial class RotaryPhoneSystem : SharedRotaryPhoneSystem
{
    private const int PhoneNumberMin = 11111;
    private const int PhoneNumberMax = 99999;
    private const string PhoneJoint = "jointphone";
    private readonly Dictionary<int, EntityUid> _numbers = new();

    [Dependency] private readonly SharedChatSystem _chat = default!;
    [Dependency] private readonly SharedLanguageSystem _language = default!;
    [Dependency] private readonly IChatManager _chatManager = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedJointSystem _joint = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedDeviceLinkSystem _deviceLink = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RotaryPhoneComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RotaryPhoneComponent, EntityTerminatingEvent>(OnTerminating);
        SubscribeLocalEvent<RotaryPhoneHolderComponent, EntityTerminatingEvent>(OnStandTerminating);
        SubscribeLocalEvent<RotaryPhoneComponent, EntGotRemovedFromContainerMessage>(OnPickup);
        SubscribeLocalEvent<RotaryPhoneComponent, EntGotInsertedIntoContainerMessage>(OnInsert);
        SubscribeLocalEvent<RotaryPhoneComponent, ListenEvent>(OnListen);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneKeypadMessage>(OnKeyPadPressed);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneKeypadClearMessage>(OnKeyPadClear);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneBookPressedMessage>(OnPhoneBookButtonPressed);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneNameChangedMessage>(OnPhoneNameChanged);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneCategoryChangedMessage>(OnPhoneCategoryChanged);
        SubscribeLocalEvent<RotaryPhoneComponent, PhoneDialedMessage>(OnDial);
        SubscribeLocalEvent<RotaryPhoneComponent, BoundUIOpenedEvent>(OnOpen);
        SubscribeLocalEvent<RotaryPhoneComponent, BoundUIClosedEvent>(OnClose);
    }

    private void OnMapInit(Entity<RotaryPhoneComponent> ent, ref MapInitEvent args)
    {
        // A phone in a saved, not-yet-initialized map must retain its prototype defaults.
        if (ent.Comp.PhoneNumber is { } preset && _numbers.TryAdd(preset, ent.Owner))
            return;

        var number = _random.Next(PhoneNumberMin, PhoneNumberMax);
        for (var i = 0; i < PhoneNumberMax - PhoneNumberMin; i++)
        {
            if (_numbers.TryAdd(number, ent.Owner))
            {
                ent.Comp.PhoneNumber = number;
                if (ent.Comp.ConnectedPhoneStand is { } stand && TryComp<RotaryPhoneHolderComponent>(stand, out var holder))
                {
                    holder.PhoneNumber = number;
                    Dirty(stand, holder);
                }
                Dirty(ent);
                return;
            }

            if (++number == PhoneNumberMax)
                number = PhoneNumberMin;
        }

        ent.Comp.PhoneNumber = null;
    }

    private void OnTerminating(Entity<RotaryPhoneComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.PhoneNumber is { } number && _numbers.GetValueOrDefault(number) == ent.Owner)
            _numbers.Remove(number);

        Disconnect(ent);
        if (ent.Comp.ConnectedPhoneStand is not { } stand || TerminatingOrDeleted(stand))
            return;

        RemoveCord(stand);
        if (TryComp<RotaryPhoneHolderComponent>(stand, out var holder))
        {
            holder.ConnectedPhone = null;
            holder.PhoneNumber = null;
            Dirty(stand, holder);
        }
    }

    private void OnStandTerminating(Entity<RotaryPhoneHolderComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ent.Comp.ConnectedPhone is { } phone && !TerminatingOrDeleted(phone))
            QueueDel(phone);
    }

    private void OnPickup(Entity<RotaryPhoneComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        ent.Comp.ConnectedPlayer = null;
        ClearNumber(ent);

        var stand = args.Container.Owner;
        if (TerminatingOrDeleted(ent) || TerminatingOrDeleted(stand)
            || !TryComp<RotaryPhoneHolderComponent>(stand, out var holder))
            return;

        ent.Comp.Engaged = true;
        _appearance.SetData(stand, RotaryPhoneLayers.Layer, RotaryPhoneVisuals.Ear);

        if (Transform(stand).MapID != MapId.Nullspace && Transform(ent).MapID != MapId.Nullspace)
        {
            var visuals = EnsureComp<JointVisualsComponent>(stand);
            visuals.Sprite = holder.RopeSprite;
            visuals.Target = ent.Owner;
            Dirty(stand, visuals);
            var joint = _joint.CreateDistanceJoint(stand, ent.Owner, id: PhoneJoint);
            joint.MaxLength = 3;
            joint.Stiffness = 0.5f;
            joint.MinLength = 0;
        }

        if (ent.Comp.ConnectedPhone is { } caller && TryComp<RotaryPhoneComponent>(caller, out var other)
            && other.ConnectedPhone == ent.Owner)
        {
            other.SoundEntity = _audio.Stop(other.SoundEntity);
            ent.Comp.SoundEntity = _audio.Stop(ent.Comp.SoundEntity);
            ent.Comp.Connected = other.Connected = true;
            Dirty(caller, other);
            Dirty(ent);
        }

        _deviceLink.InvokePort(stand, ent.Comp.PickUpPort);
    }

    private void RemoveCord(EntityUid stand)
    {
        _joint.RemoveJoint(stand, PhoneJoint);
        RemComp<JointVisualsComponent>(stand);
    }

    private void OnInsert(Entity<RotaryPhoneComponent> ent, ref EntGotInsertedIntoContainerMessage args)
    {
        var stand = args.Container.Owner;
        if (!TryComp<RotaryPhoneHolderComponent>(stand, out var holder))
        {
            if (Hands.TryGetHand(stand, args.Container.ID, out _))
                ent.Comp.ConnectedPlayer = stand;
            return;
        }

        var pickedUp = ent.Comp.Engaged;
        holder.PhoneNumber = ent.Comp.PhoneNumber;
        holder.ConnectedPhone = ent.Owner;
        Dirty(stand, holder);
        ent.Comp.Name ??= holder.Name;
        ent.Comp.ConnectedPhoneStand = stand;
        ent.Comp.Engaged = false;
        ent.Comp.ConnectedPlayer = null;
        RemoveCord(stand);
        Disconnect(ent);
        _appearance.SetData(stand, RotaryPhoneLayers.Layer, RotaryPhoneVisuals.Base);
        Dirty(ent);
        if (pickedUp)
            _deviceLink.InvokePort(stand, ent.Comp.HangUpPort);
    }

    private void Disconnect(Entity<RotaryPhoneComponent> ent)
    {
        ent.Comp.SoundEntity = _audio.Stop(ent.Comp.SoundEntity);
        ent.Comp.Connected = false;
        var remote = ent.Comp.ConnectedPhone;
        ent.Comp.ConnectedPhone = null;
        if (remote is not { } id || TerminatingOrDeleted(id)
            || !TryComp<RotaryPhoneComponent>(id, out var other) || other.ConnectedPhone != ent.Owner)
            return;

        other.SoundEntity = _audio.Stop(other.SoundEntity);
        if (other.Connected)
            _audio.PlayPvs(other.HangUpSoundLocal, id, AudioParams.Default.WithMaxDistance(2.5f));
        else if (other.ConnectedPhoneStand is { } stand && !TerminatingOrDeleted(stand))
            _appearance.SetData(stand, RotaryPhoneLayers.Layer, RotaryPhoneVisuals.Base);

        other.Connected = false;
        other.ConnectedPhone = null;
        Dirty(id, other);
    }

    private void OnDial(Entity<RotaryPhoneComponent> ent, ref PhoneDialedMessage args)
    {
        if (!CanDial(ent, args) || ent.Comp.ConnectedPhone != null
            || ent.Comp.DialedNumber is not { } number || !_numbers.TryGetValue(number, out var phone)
            || phone == ent.Owner || !TryComp<RotaryPhoneComponent>(phone, out var other)
            || other.ConnectedPhoneStand is not { } stand || Transform(phone).MapID == MapId.Nullspace)
            return;

        if (other.Engaged || other.ConnectedPhone != null)
        {
            _audio.PlayPvs(ent.Comp.BusySound, ent.Owner, AudioParams.Default.WithMaxDistance(2.5f));
            return;
        }

        ent.Comp.ConnectedPhone = phone;
        other.ConnectedPhone = ent.Owner;
        ent.Comp.SoundEntity = _audio.PlayPvs(ent.Comp.RingingSound, ent.Owner, AudioParams.Default.WithLoop(true).WithMaxDistance(2.5f))?.Entity;
        other.SoundEntity = _audio.PlayPvs(other.RingSound, phone, AudioParams.Default.WithLoop(true))?.Entity;
        Dirty(ent);
        Dirty(phone, other);

        _appearance.SetData(stand, RotaryPhoneLayers.Layer, RotaryPhoneVisuals.Ring);
        Popup.PopupEntity(Loc.GetString("phone-popup-ring", ("location", ent.Comp.Name ?? Loc.GetString("phone-number-unknown"))), phone, PopupType.Medium);
        if (ent.Comp.ConnectedPhoneStand is { } origin)
            _deviceLink.InvokePort(origin, ent.Comp.OutGoingPort);
        _deviceLink.InvokePort(stand, other.RingPort);
    }

    private void OnListen(Entity<RotaryPhoneComponent> ent, ref ListenEvent args)
    {
        // Ringing alone must never relay speech. Do not feed a speakerphone back into another phone.
        if (!ent.Comp.Connected || ent.Comp.ConnectedPhone is not { } receiver
            || HasComp<RotaryPhoneComponent>(args.Source) || HasComp<RadioSpeakerComponent>(args.Source)
            || !TryComp<RotaryPhoneComponent>(receiver, out var remote)
            || !remote.Connected || remote.ConnectedPhone != ent.Owner)
            return;

        var language = args.Language ?? _language.GetLanguage(args.Source);
        if (!language.SpeechOverride.RequireSpeech)
            return;

        // Never identify an unknown voice by the underlying entity's name.
        var name = args.VoiceName ?? Loc.GetString("phone-number-unknown");
        if (remote.SpeakerPhone)
        {
            _chat.TrySendInGameICMessage(receiver, args.Message, InGameICChatType.Speak,
                ChatTransmitRange.HideChat, hideLog: true, checkRadioPrefix: false,
                nameOverride: name, languageOverride: language);
            return;
        }

        if (remote.ConnectedPlayer is not { } user || !TryComp<ActorComponent>(user, out var actor)
            || !Hands.IsHolding(user, receiver))
            return;

        var access = new ChatMessageOverrideInRange(language.SpeechOverride.RequireSpeech, language.SpeechOverride.RequireSight);
        RaiseLocalEvent(user, ref access);
        if (access.Cancelled)
            return;

        var heard = _language.CanUnderstand(user, language.ID)
            ? args.Message
            : _language.ObfuscateSpeech(args.Message, language);
        var sound = _audio.GetAudioPath(_audio.ResolveSound(ent.Comp.SpeakSound));
        var message = Loc.GetString("phone-speak", ("name", FormattedMessage.EscapeText(name)),
            ("message", FormattedMessage.EscapeText(heard)));
        _chatManager.ChatMessageToOne(ChatChannel.Local, heard, message, receiver, false,
            actor.PlayerSession.Channel, Color.FromHex("#9956D3"), true, sound, -12);
    }
}
