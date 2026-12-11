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
public sealed class StationRadioReceiverVolumeSystem : EntitySystem
{
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly IConfigurationManager _configuration = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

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
        var query = EntityQueryEnumerator<AudioComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var audio, out var xform))
        {
            if (!HasComp<StationRadioReceiverAudioComponent>(uid) &&
                !HasComp<StationRadioReceiverComponent>(xform.ParentUid))
            {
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
}
