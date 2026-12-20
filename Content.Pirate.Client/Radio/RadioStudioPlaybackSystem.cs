// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Client.VoiceChat;
using Content.Goobstation.Shared.VoiceChat;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Power.EntitySystems;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Pirate.Client.Radio;

/// <summary>Listen to one radio at a time, including its copies audible through deck openings.</summary>
public sealed class RadioStudioPlaybackSystem : EntitySystem
{
    [Dependency] private readonly VoiceChatManager _transport = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IAudioManager _manager = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private VoicePlaybackStream? _playback;
    private uint _streamId;
    private VoicePlaybackParams _parameters;
    private TimeSpan _nextTune;

    public override void Initialize()
    {
        base.Initialize();
        _transport.StudioFrame += OnFrame;
    }

    public override void Shutdown()
    {
        _transport.StudioFrame -= OnFrame;
        Stop();
        base.Shutdown();
    }

    private void Stop()
    {
        _playback?.Dispose();
        _playback = null;
        _streamId = 0;
    }

    private void OnFrame(MsgRadioStudioFrame frame)
    {
        if (frame.Stream == 0 || frame.Payload.Length != MsgRadioStudioFrame.EncodedBytes ||
            frame.Payload[2] >= VoiceCodec.StepCount)
            return;

        var now = _timing.RealTime;
        Tune(now);
        if (_streamId != frame.Stream)
            return;

        var pcm = new short[MsgRadioStudioFrame.Samples];
        VoiceFormats.Decode(frame.Payload, 4, pcm);
        _playback ??= new VoicePlaybackStream(_manager, MsgRadioStudioFrame.SampleRate);
        _playback.AddFrame(frame.Sequence, 0, pcm, now);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_playback == null)
            return;

        var now = _timing.RealTime;
        if (now - _playback.LastActivity > TimeSpan.FromSeconds(0.5))
        {
            Stop();
            return;
        }

        Tune(now);
        _playback?.Update(now, _parameters);
    }

    private void Tune(TimeSpan now)
    {
        if (now < _nextTune)
            return;
        _nextTune = now + TimeSpan.FromMilliseconds(50);
        var stream = FindReceiver(_audio.GetListenerCoordinates(), out _parameters);
        if (stream != _streamId)
        {
            Stop();
            _streamId = stream;
        }
    }

    public uint FindReceiver(MapCoordinates listener, out VoicePlaybackParams parameters)
    {
        parameters = default;
        var volume = _cfg.GetCVar(PirateVars.StationRadioReceiverVolume);
        if (!float.IsFinite(volume) || volume <= 0f)
            return 0;

        var best = float.MaxValue;
        uint stream = 0;
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var radio, out var transform))
        {
            if (radio.StudioStream == 0 || !radio.Active || radio.Volume <= 0 || !_power.IsPowered(uid))
                continue;

            var gain = volume * radio.Volume * (1f - radio.Interference * 0.7f);
            if (!float.IsFinite(gain) || gain <= 0f)
                continue;

            if (radio.PersonalListener is { } owner)
            {
                if (owner != _players.LocalEntity || !_transform.ContainsEntity(owner, (uid, transform)))
                    continue;

                // One non-positional stream takes precedence over nearby speakers.
                parameters = new VoicePlaybackParams(Vector2.Zero, Math.Min(gain, 1f), 0f, 1f, 1f, 1f, true, 1f);
                return radio.StudioStream;
            }

            var pos = _transform.GetMapCoordinates(transform);
            var range = radio.BoostVolume ? radio.BoostedParams.MaxDistance : radio.DefaultParams.MaxDistance;
            if (!listener.InRange(pos, range))
                continue;
            var distance = Vector2.DistanceSquared(listener.Position, pos.Position);
            if (distance >= best)
                continue;

            best = distance;
            stream = radio.StudioStream;
            parameters = new VoicePlaybackParams(pos.Position, Math.Min(gain, 1f), 0f,
                _audio.GetAudioDistance(1f), _audio.GetAudioDistance(range), 1f, false, 1f);
        }

        return stream;
    }
}
