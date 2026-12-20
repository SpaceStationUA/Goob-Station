// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.StationRadio.Systems;
using Content.Shared._Pirate.Audio;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio.Components;
using Robust.Client.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Configuration;

namespace Content.Pirate.Client._Pirate.Audio;

/// <summary>
/// Applies a client-side volume setting only to station radio receiver audio.
/// </summary>
public sealed partial class StationRadioReceiverVolumeSystem : EntitySystem
{
    [Dependency] private StationRadioReceiverSystem _receivers = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IConfigurationManager _configuration = default!;
    [Dependency] private SharedTransformSystem _transform = default!;

    private float _volumeOffsetDb;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesOutsidePrediction = true;
        UpdatesAfter.Add(typeof(AudioSystem));
        UpdatesAfter.Add(typeof(StationRadioReceiverSystem));

        Subs.CVar(
            _configuration,
            PirateVars.StationRadioReceiverVolume,
            gain => _volumeOffsetDb = SharedAudioSystem.GainToVolume(gain),
            true);
    }

    public override void FrameUpdate(float frameTime)
    {
        var listener = _audio.GetListenerCoordinates();
        var personal = _receivers.PersonalReceiver;
        var query = EntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var audio, out var xform))
        {
            if (!TryComp<StationRadioReceiverComponent>(xform.ParentUid, out var speaker) &&
                !HasComp<StationRadioReceiverAudioComponent>(uid))
                continue;

            // Keep other stations audible, but never double a song already playing on this PDA.
            if (speaker != null && personal is { Volume: > 0f } && IsDuplicate(uid, speaker, personal))
            {
                audio.Gain = 0f;
                continue;
            }

            // A cross-deck view can include both the real radio and its projected copy.
            // Preserve the audio system's map and distance cutoff when applying personal volume.
            if (!listener.InRange(_transform.GetMapCoordinates(xform), audio.Params.MaxDistance))
            {
                audio.Gain = 0f;
                continue;
            }

            audio.Volume = audio.Params.Volume + _volumeOffsetDb;
        }
    }

    private static bool IsDuplicate(EntityUid audio, StationRadioReceiverComponent speaker, StationRadioReceiverComponent personal)
    {
        foreach (var (source, stream) in speaker.Streams)
        {
            if (stream.Stream == audio)
                return personal.Streams.ContainsKey(source);
        }
        return false;
    }
}
