// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;  // goob - intermap transmitters
using Content.Goobstation.Shared.Communications; // goob - intermap transmitters
using Content.Goobstation.Shared.Loudspeaker.Events; // goob - loudspeakers
using Content.Server.Administration.Logs;
using Content.Server.Chat.Systems;
using Content.Server._EinsteinEngines.Language;
using Content.Server.Power.Components;
using Content.Shared.Chat;
using Content.Shared.Database;
using Content.Shared._EinsteinEngines.Language;
using Content.Shared.Radio;
using Content.Shared.Radio.Components;
using Content.Shared.Speech;
using Content.Shared.Ghost; // Pirate - Handheld Radios port
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Replays;
using Robust.Shared.Utility;
using Content.Shared.Access.Systems; // Goobstation
using Content.Shared.Chat.RadioIconsEvents; // Goobstation
using Content.Shared.Whitelist; // Goobstation
using Content.Shared.StatusIcon; // Goobstation
using Content.Goobstation.Shared.Radio; // Goobstation
using Content.Server._Pirate.ListeningPost.Components; // Pirate - listening post long-range radio
using Content.Shared._Pirate.Radio; // Pirate: radio sounds
using Content.Shared._Pirate.ZLevels.Core.EntitySystems; // Pirate: multiz

using Content.Shared.Mobs.Systems; // Pirate
using Content.Shared.Popups; // Pirate

namespace Content.Server.Radio.EntitySystems;

/// <summary>
///     This system handles intrinsic radios and the general process of converting radio messages into chat messages.
/// </summary>
public sealed partial class RadioSystem : EntitySystem
{
    [Dependency] private readonly INetManager _netMan = default!;
    [Dependency] private readonly IReplayRecordingManager _replay = default!;
    [Dependency] private readonly IAdminLogManager _adminLogger = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly RadioJobIconSystem _radioIconSystem = default!; // Goobstation - radio icons
    [Dependency] private readonly LanguageSystem _language = default!; // Einstein Engines - Language
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!; // Goobstation - Whitelisted radio channels
    [Dependency] private readonly CESharedZLevelsSystem _zLevels = default!; // Pirate: multiz

    // set used to prevent radio feedback loops.
    private readonly HashSet<string> _messages = new();

    private EntityQuery<TelecomExemptComponent> _exemptQuery;

    [Dependency] private readonly MobStateSystem _experimentMobState = default!; // Pirate
    [Dependency] private readonly SharedPopupSystem _experimentPopup = default!; // Pirate

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<IntrinsicRadioReceiverComponent, RadioReceiveEvent>(OnIntrinsicReceive);
        SubscribeLocalEvent<IntrinsicRadioTransmitterComponent, EntitySpokeEvent>(OnIntrinsicSpeak);
        SubscribeLocalEvent<IntrinsicRadioReceiverComponent, RadioReceiveAttemptEvent>(OnIntrinsicReceiveAttempt); // Goobstation

        _exemptQuery = GetEntityQuery<TelecomExemptComponent>();
    }

    private void OnIntrinsicSpeak(EntityUid uid, IntrinsicRadioTransmitterComponent component, EntitySpokeEvent args)
    {
        if (args.Channel != null
            && component.Channels.Contains(args.Channel.ID)
            && _whitelist.IsWhitelistPassOrNull(args.Channel.SendWhitelist, uid)) // Goobstation - Whitelisted radio channels
        {
            SendRadioMessage(uid, args.Message, args.Channel, uid, args.Language); // Einstein Engines - Language
            args.Channel = null; // prevent duplicate messages from other listeners.
        }
    }

    //Nuclear-14
    /// <summary>
    /// Gets the message frequency, if there is no such frequency, returns the standard channel frequency.
    /// </summary>
    public int GetFrequency(EntityUid source, RadioChannelPrototype channel)
    {
        if (TryComp<RadioMicrophoneComponent>(source, out var radioMicrophone))
            return radioMicrophone.Frequency;

        return channel.Frequency;
    }

    private void OnIntrinsicReceive(EntityUid uid, IntrinsicRadioReceiverComponent component, ref RadioReceiveEvent args)
    {
        if (TryComp(uid, out ActorComponent? actor))
        {
            // Einstein Engines - Languages begin
            var listener = component.Owner;
            var msg = args.OriginalChatMsg;

            if (listener != null && !_language.CanUnderstand(listener, args.Language.ID))
                msg = args.LanguageObfuscatedChatMsg;

            _netMan.ServerSendMessage(new MsgChatMessage { Message = msg }, actor.PlayerSession.Channel);
            // Einstein Engines - Languages end
        }
    }

    // Goobstation - Whitelisted radio channels
    private void OnIntrinsicReceiveAttempt(EntityUid uid, IntrinsicRadioReceiverComponent component, ref RadioReceiveAttemptEvent args)
    {
        args.Cancelled = _whitelist.IsWhitelistFail(args.Channel.ReceiveWhitelist, uid);
    }

    /// <summary>
    /// Send radio message to all active radio listeners
    /// </summary>
    public void SendRadioMessage(
        EntityUid messageSource,
        string message,
        ProtoId<RadioChannelPrototype> channel,
        EntityUid radioSource,
        int? frequency = null, // Pirate - Handheld Radios port
        LanguagePrototype? language = null,
        bool escapeMarkup = true)
    {
        SendRadioMessage(messageSource, message, _prototype.Index(channel), radioSource, escapeMarkup: escapeMarkup, frequency: frequency, language: language); // Einstein Engines - Language // Pirate - frequency
    }

    /// <summary>
    /// Send radio message to all active radio listeners
    /// </summary>
    /// <param name="messageSource">Entity that spoke the message</param>
    /// <param name="radioSource">Entity that picked up the message and will send it, e.g. headset</param>
    public void SendRadioMessage(
        EntityUid messageSource,
        string message,
        RadioChannelPrototype channel,
        EntityUid radioSource,
        LanguagePrototype? language = null,
        int? frequency = null, // Pirate - Handheld Radios port
        bool escapeMarkup = true)
    {
        // Einstein Engines - Language begin
        if (language == null)
            language = _language.GetLanguage(messageSource);

        if (!language.SpeechOverride.AllowRadio && !LanguageRadioOverride(messageSource, ref language)) // Goob
            return;
        // Einstein Engines - Language end

        if (_experimentMobState.IsSoftCritical(messageSource)) // Pirate: soft critical prevents radio use.
        {
            _experimentPopup.PopupEntity(Loc.GetString("radio-failed-to-send-soft-critical"), messageSource, messageSource, PopupType.Medium);
            return;
        }

        // TODO if radios ever garble / modify messages, feedback-prevention needs to be handled better than this.
        if (!_messages.Add(message))
            return;

        var evt = new TransformSpeakerNameEvent(messageSource, MetaData(messageSource).EntityName) { Context = Content.Shared._Pirate.VoiceMask.SpeakerNameContext.Radio, RadioChannel = channel.ID }; // Pirate: voice mask modes
        RaiseLocalEvent(messageSource, evt);

        // Goob - Job icons
        if (_radioIconSystem.TryGetJobIcon(messageSource, out var jobIcon, out var jobName))
        {
            var iconEvent = new TransformSpeakerJobIconEvent(messageSource, jobIcon.Value, jobName);
            RaiseLocalEvent(messageSource, iconEvent);

            jobIcon = iconEvent.JobIcon;
            jobName = iconEvent.JobName;
        }

        var name = evt.VoiceName;
        name = FormattedMessage.EscapeText(name);

        SpeechVerbPrototype speech;
        if (evt.SpeechVerb != null && _prototype.Resolve(evt.SpeechVerb, out var evntProto))
            speech = evntProto;
        else
            speech = _chat.GetSpeechVerb(messageSource, message);

        var content = escapeMarkup
            ? FormattedMessage.EscapeText(message)
            : message;

        // var wrappedMessage = Loc.GetString(speech.Bold ? "chat-radio-message-wrap-bold" : "chat-radio-message-wrap",
        //     ("color", channel.Color),
        //     ("fontType", speech.FontId),
        //     ("fontSize", speech.FontSize),
        //     ("verb", Loc.GetString(_random.Pick(speech.SpeechVerbStrings))),
        //     ("channel", $"\\[{channel.LocalizedName}\\]"),
        //     ("name", name),
        //     ("message", content));
        var wrappedMessage = WrapRadioMessage(messageSource, channel, name, content, language, frequency, jobIcon, jobName); // Einstein Engines - Language // Pirate - frequency

        // most radios are relayed to chat, so lets parse the chat message beforehand
        // var chat = new ChatMessage(
        //     ChatChannel.Radio,
        //     message,
        //     wrappedMessage,
        //     NetEntity.Invalid,
        //     null);
        // var chatMsg = new MsgChatMessage { Message = chat };
        // var ev = new RadioReceiveEvent(message, messageSource, channel, radioSource, chatMsg);
        // Goobstation - Chat Pings
        // Added GetNetEntity(messageSource), to source
        var msg = new ChatMessage(ChatChannel.Radio, content, wrappedMessage, GetNetEntity(messageSource), null);

        // Einstein Engines - Language begin
        var obfuscated = _language.ObfuscateSpeech(content, language);
        // Goobstation - Chat Pings
        // Added GetNetEntity(messageSource), to source
        var obfuscatedWrapped = WrapRadioMessage(messageSource, channel, name, obfuscated, language, frequency, jobIcon, jobName); // Pirate - frequency
        var notUdsMsg = new ChatMessage(ChatChannel.Radio, obfuscated, obfuscatedWrapped, GetNetEntity(messageSource), null);
        // Pirate: a voice mask hides the speaker, language obfuscation does not.
        msg.SenderAttachedAt = notUdsMsg.SenderAttachedAt = _chat.GetSenderAttachment(messageSource, name);
        var ev = new RadioReceiveEvent(messageSource, channel, msg, notUdsMsg, language, radioSource);
        // Einstein Engines - Language end

        var sendAttemptEv = new RadioSendAttemptEvent(channel, radioSource);
        RaiseLocalEvent(ref sendAttemptEv);
        RaiseLocalEvent(radioSource, ref sendAttemptEv);
        var canSend = !sendAttemptEv.Cancelled;

        var sourceCoverage = _zLevels.GetGridCoverage(radioSource); // Pirate: multiz
        var sourceMapId = sourceCoverage.FallbackMapId; // Pirate: multiz
        var hasActiveServer = HasActiveServer(sourceCoverage, channel.ID, channel.MapWide); // Pirate: map-wide radio - extends Pirate: multiz
        var sourceServerExempt = _exemptQuery.HasComp(radioSource);
        var sourceCoverageExempt = HasComp<ListeningPostRadioComponent>(radioSource); // Pirate: listening post radio

        // Pirate start - handheld radios port
        if (frequency == null)
            frequency = GetFrequency(messageSource, channel);
        // Pirate end - handheld radios port

        #region Pirate: radio sounds
        var importantRadioSound = HasComp<HeadsetComponent>(radioSource) && HasActiveRadioLoudspeaker(messageSource);
        if (canSend) 
        {
            // Pirate station radio records accepted radio chat, never voice chat audio.
            if (channel.ID == "RadioShow")
            {
                var speechEvent = new StationRadioSpeechEvent(evt.VoiceName, message, language.ID);
                RaiseLocalEvent(radioSource, ref speechEvent);
            }

            var soundEv = new PirateRadioSentEvent(messageSource, channel, radioSource, frequency.Value);
            RaiseLocalEvent(radioSource, ref soundEv);
        } 
        #endregion

        RadioReceiveEvent? aiMessage = null; // Pirate: only the station AI receives clickable speaker names.
        var radioQuery = EntityQueryEnumerator<ActiveRadioComponent, TransformComponent>();

        while (canSend && radioQuery.MoveNext(out var receiver, out var radio, out var transform))
        {
            if (!radio.ReceiveAllChannels)
            {
                if (!radio.Channels.Contains(channel.ID) || (TryComp<IntercomComponent>(receiver, out var intercom) &&
                                                             !intercom.SupportedChannels.Contains(channel.ID)))
                    continue;
            }

            // Pirate start - Handheld Radios port
            if (!HasComp<GhostComponent>(receiver) && GetFrequency(receiver, channel) != frequency)
                continue;
            // Pirate end - Handheld Radios port

            var receiverCoverageExempt = HasComp<ListeningPostRadioComponent>(receiver); // Pirate: listening post radio
            #region Pirate: map-wide radio
            var receiverInMapWideCoverage = channel.MapWide && transform.MapID == sourceMapId;
            if (!channel.LongRange && !receiverInMapWideCoverage &&
                !_zLevels.IsInCoverage(sourceCoverage, receiver, transform) && // Pirate: multiz
                !radio.GlobalReceive && !sourceCoverageExempt && !receiverCoverageExempt &&
                !(HasActiveTransmitter(transform.MapID) && HasActiveTransmitter(sourceMapId))) // goob - intermap transmitters
                continue;
            #endregion

            // don't need telecom server for long range channels or handheld radios and intercoms
            var needServer = !channel.LongRange && !sourceServerExempt;
            if (needServer && !hasActiveServer)
                continue;

            // check if message can be sent to specific receiver
            var attemptEv = new RadioReceiveAttemptEvent(channel, radioSource, receiver);
            RaiseLocalEvent(ref attemptEv);
            RaiseLocalEvent(receiver, ref attemptEv);
            if (attemptEv.Cancelled)
                continue;

            // send the message
            var receiveSoundEv = new PirateRadioReceivedEvent(messageSource, channel, radioSource, receiver, frequency.Value, importantRadioSound); // Pirate: radio sounds
            RaiseLocalEvent(receiver, ref receiveSoundEv); // Pirate: radio sounds
            if (HasComp<Content.Shared.Silicons.StationAi.StationAiHeldComponent>(receiver))
            {
                // Pirate: keep the shared message intact for ordinary radios and the replay.
                aiMessage ??= ev with
                {
                    OriginalChatMsg = LinkSpeaker(msg),
                    LanguageObfuscatedChatMsg = LinkSpeaker(notUdsMsg),
                };
                var linked = aiMessage.Value;
                RaiseLocalEvent(receiver, ref linked);

                ChatMessage LinkSpeaker(ChatMessage original)
                {
                    var link = $"[airadiolink target=\"{GetNetEntity(messageSource)}\" channel=\"{FormattedMessage.EscapeStringParameter(channel.ID)}\"]{name}[/airadiolink]";
                    var wrapped = WrapRadioMessage(messageSource, channel, link, original.Message, language, frequency, jobIcon, jobName);
                    return new ChatMessage(original.Channel, original.Message, wrapped, original.SenderEntity, original.SenderKey)
                    {
                        SenderAttachedAt = original.SenderAttachedAt, // Pirate
                    };
                }
            }
            else
                RaiseLocalEvent(receiver, ref ev);
        }

        if (name != Name(messageSource))
            _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Radio message from {ToPrettyString(messageSource):user} as {name} on {channel.LocalizedName}: {message}");
        else
            _adminLogger.Add(LogType.Chat, LogImpact.Low, $"Radio message from {ToPrettyString(messageSource):user} on {channel.LocalizedName}: {message}");

        _replay.RecordServerMessage(msg); // Einstein Engines - Language
        _messages.Remove(message);
    }

    // Einstein Engines - Language begin
    private string WrapRadioMessage(
        EntityUid source,
        RadioChannelPrototype channel,
        string name,
        string message,
        LanguagePrototype language,
        int? frequency = null, // Pirate - Handheld Radios port
        ProtoId<JobIconPrototype>? jobIcon = null, // Goob edit // Pirate - "null"
        string? jobName = null) // Gaby Radio icons
    {
        // TODO: code duplication with ChatSystem.WrapMessage
        var speech = _chat.GetSpeechVerb(source, message);
        var languageColor = channel.Color;

        // Goobstation - Bolded Language Overrides begin
        var wrapId = speech.Bold ? "chat-radio-message-wrap-bold" : "chat-radio-message-wrap";
        if (speech.Bold && language.SpeechOverride.BoldFontId != null)
            wrapId = "chat-radio-message-wrap-bolded-language";
        // Goobstation end

        if (language.SpeechOverride.Color is { } colorOverride)
            languageColor = Color.InterpolateBetween(Color.White, colorOverride, colorOverride.A); // Changed first param to Color.White so it shows color correctly.

        var languageDisplay = language.IsVisibleLanguage
            ? Loc.GetString("chat-manager-language-prefix", ("language", language.ChatName))
            : "";

        // goob start - loudspeakers

        int? loudSpeakFont = null;

        var getLoudspeakerEv = new GetLoudspeakerEvent();
        RaiseLocalEvent(source, ref getLoudspeakerEv);

        if (getLoudspeakerEv.Loudspeakers != null)
            foreach (var loudspeaker in getLoudspeakerEv.Loudspeakers)
            {
                var loudSpeakerEv = new GetLoudspeakerDataEvent();
                RaiseLocalEvent(loudspeaker, ref loudSpeakerEv);

                if (loudSpeakerEv.IsActive && loudSpeakerEv.AffectRadio)
                {
                    loudSpeakFont = loudSpeakerEv.FontSize;
                    break;
                }
            }

        var nameString = jobIcon is null // (unrelated to loudspeakers but still goob)
            ? name
            : Loc.GetString("chat-radio-message-name-with-icon", ("jobIcon", jobIcon), ("jobName", jobName ?? ""), ("name", name));
        // goob end

        // Pirate start - Handheld Radios port
        string channelText;
        if (channel.ShowFrequency && frequency.HasValue)
            channelText = $"\\[{frequency}\\]";
        else
            channelText = $"\\[{channel.LocalizedName}\\]";
        // Pirate end - Handheld Radios port

        return Loc.GetString(wrapId,
            ("color", channel.Color),
            ("channelId", channel.ID), // Goob
            ("languageOverride", language.SpeechOverride.Color is null ? "none" : languageColor.ToHex()), // Goob
            ("languageColor", languageColor),
            ("fontType", language.SpeechOverride.FontId ?? speech.FontId),
            ("fontSize", loudSpeakFont ?? language.SpeechOverride.FontSize ?? speech.FontSize), // goob edit - "loudSpeakFont"
            ("boldFontType", language.SpeechOverride.BoldFontId ?? language.SpeechOverride.FontId ?? speech.FontId), // Goob Edit - Custom Bold Fonts
            ("verb", Loc.GetString(_random.Pick(speech.SpeechVerbStrings))),
            ("channel", channelText), // Pirate - Handheld Radios port
            ("name", nameString), // goob
            ("message", message),
            ("language", languageDisplay));
    }
    // Einstein Engines - Language end

    // Goobstation - Voice chat
    public void GetVoiceReceivers(EntityUid radioSource, RadioChannelPrototype channel, List<EntityUid> receivers)

    {
        var sendAttemptEv = new RadioSendAttemptEvent(channel, radioSource);
        RaiseLocalEvent(ref sendAttemptEv);
        RaiseLocalEvent(radioSource, ref sendAttemptEv);
        if (sendAttemptEv.Cancelled)
            return;

        var sourceCoverage = _zLevels.GetGridCoverage(radioSource); // Pirate: multiz voice radio follows text radio coverage.
        var sourceMapId = sourceCoverage.FallbackMapId;
        var hasActiveServer = HasActiveServer(sourceCoverage, channel.ID, channel.MapWide);
        var sourceServerExempt = _exemptQuery.HasComp(radioSource);

        var radioQuery = EntityQueryEnumerator<ActiveRadioComponent, TransformComponent>();
        while (radioQuery.MoveNext(out var receiver, out var radio, out var transform))
        {
            if (!radio.ReceiveAllChannels)
            {
                if (!radio.Channels.Contains(channel.ID) || (TryComp<IntercomComponent>(receiver, out var intercom) &&
                                                             !intercom.SupportedChannels.Contains(channel.ID)))
                    continue;
            }

            var receiverInMapWideCoverage = channel.MapWide && transform.MapID == sourceMapId;
            if (!channel.LongRange && !receiverInMapWideCoverage &&
                !_zLevels.IsInCoverage(sourceCoverage, receiver, transform) && !radio.GlobalReceive &&
                !(HasActiveTransmitter(transform.MapID) && HasActiveTransmitter(sourceMapId)))
                continue;

            if (!channel.LongRange && !sourceServerExempt && !hasActiveServer)
                continue;

            var attemptEv = new RadioReceiveAttemptEvent(channel, radioSource, receiver);
            RaiseLocalEvent(ref attemptEv);
            RaiseLocalEvent(receiver, ref attemptEv);
            if (attemptEv.Cancelled)
                continue;

            receivers.Add(receiver);
        }
    }

    /// <inheritdoc cref="TelecomServerComponent"/>
    private bool HasActiveServer(CEZGridCoverage coverage, string channelId, bool mapWide) // Pirate: map-wide radio - extends Pirate: multiz
    {
        // Pirate: the welcome channel shares Common's relay, not its audience.
        if (channelId == "PirateGreeting")
            channelId = SharedChatSystem.CommonChannel;
        else if (channelId == "PirateBitrunning")
            channelId = "Supply"; // Pirate: Nova routes bitrunner traffic through the cargo relay.

        var servers = EntityQueryEnumerator<TelecomServerComponent, EncryptionKeyHolderComponent, ApcPowerReceiverComponent, TransformComponent>(); // Pirate: multiz
        while (servers.MoveNext(out var server, out _, out var keys, out var power, out var transform)) // Pirate: multiz
        {
            #region Pirate: map-wide radio
            var serverInCoverage = mapWide
                ? transform.MapID == coverage.FallbackMapId
                : _zLevels.IsInCoverage(coverage, server, transform); // Pirate: multiz
            #endregion

            if (serverInCoverage && // Pirate: multiz
                power.Powered &&
                keys.Channels.Contains(channelId))
            {
                return true;
            }
        }
        return false;
    }

    /// <inheritdoc cref="TelecomServerComponent"/>
    private bool HasActiveTransmitter(MapId mapId)
    {
        return EntityQuery<TelecomTransmitterComponent, ApcPowerReceiverComponent, TransformComponent>()
            .Any(server => server.Item3.MapID == mapId && server.Item2.Powered);
    }
    // goob end

    #region Pirate: radio sounds
    private bool HasActiveRadioLoudspeaker(EntityUid source)
    {
        var getLoudspeakerEv = new GetLoudspeakerEvent();
        RaiseLocalEvent(source, ref getLoudspeakerEv);

        if (getLoudspeakerEv.Loudspeakers == null)
            return false;

        foreach (var loudspeaker in getLoudspeakerEv.Loudspeakers)
        {
            var loudSpeakerEv = new GetLoudspeakerDataEvent();
            RaiseLocalEvent(loudspeaker, ref loudSpeakerEv);

            if (loudSpeakerEv.IsActive && loudSpeakerEv.AffectRadio)
                return true;
        }

        return false;
    }
    #endregion
}
