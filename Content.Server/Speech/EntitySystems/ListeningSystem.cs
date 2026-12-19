// SPDX-License-Identifier: MIT

using Content.Server.Chat.Systems;
using Content.Shared._EinsteinEngines.Language; // Pirate
using Content.Shared.Chat;
using Content.Shared.Speech;
using Content.Shared.Speech.Components;

namespace Content.Server.Speech.EntitySystems;

/// <summary>
///     This system redirects local chat messages to listening entities (e.g., radio microphones).
/// </summary>
public sealed class ListeningSystem : EntitySystem
{
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedTransformSystem _xforms = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpeak);
    }

    private void OnSpeak(EntitySpokeEvent ev)
    {
        PingListeners(ev.Source, ev.Message, ev.IsWhisper, ev.VoiceName, ev.Language); // Pirate, Einstein Engines - Languages
    }

    public void PingListeners(EntityUid source, string message, bool isWhisper, string? voiceName = null, LanguagePrototype? language = null) // Pirate, Einstein Engines - Language
    {
        // TODO whispering / audio volume? Microphone sensitivity?
        // for now, whispering just arbitrarily reduces the listener's max range.

        var xformQuery = GetEntityQuery<TransformComponent>();
        var sourceXform = xformQuery.GetComponent(source);
        var sourcePos = _xforms.GetWorldPosition(sourceXform, xformQuery);

        var attemptEv = new ListenAttemptEvent(source);
        var ev = new ListenEvent(message, source, voiceName, language); // Pirate
        var obfuscatedEv = !isWhisper ? null : new ListenEvent(_chat.ObfuscateMessageReadability(message), source, voiceName, language); // Pirate, Einstein Engines - Language
        var query = EntityQueryEnumerator<ActiveListenerComponent, TransformComponent>();

        while(query.MoveNext(out var listenerUid, out var listener, out var xform))
        {
            if (xform.MapID != sourceXform.MapID)
                continue;

            // range checks
            // TODO proper speech occlusion
            var distanceSquared = (sourcePos - _xforms.GetWorldPosition(xform, xformQuery)).LengthSquared();
            if (distanceSquared > listener.Range * listener.Range)
                continue;

            RaiseLocalEvent(listenerUid, attemptEv);
            if (attemptEv.Cancelled)
            {
                attemptEv.Uncancel();
                continue;
            }

            // Pirate: match the clear whisper radius used by chat.
            if (obfuscatedEv != null && distanceSquared > ChatSystem.WhisperClearRange * ChatSystem.WhisperClearRange)
                RaiseLocalEvent(listenerUid, obfuscatedEv);
            else
                RaiseLocalEvent(listenerUid, ev);
        }
    }
}
