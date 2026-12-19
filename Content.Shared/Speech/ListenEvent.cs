// SPDX-License-Identifier: MIT

using Content.Shared._EinsteinEngines.Language; // Pirate

namespace Content.Shared.Speech;

public sealed class ListenEvent : EntityEventArgs
{
    public readonly string Message;
    public readonly EntityUid Source;

    // Pirate: keep the original speech context, even for a partially heard whisper.
    public readonly string? VoiceName;
    public readonly LanguagePrototype? Language;

    public ListenEvent(string message, EntityUid source, string? voiceName = null, LanguagePrototype? language = null)
    {
        VoiceName = voiceName;
        Language = language;
        Message = message;
        Source = source;
    }
}

public sealed class ListenAttemptEvent : CancellableEntityEventArgs
{
    public readonly EntityUid Source;

    public ListenAttemptEvent(EntityUid source)
    {
        Source = source;
    }
}
