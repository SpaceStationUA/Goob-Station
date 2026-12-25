// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Instruments;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Instruments;
using Content.Shared.Power.EntitySystems;
using Robust.Client.Audio;
using Robust.Client.Audio.Midi;
using Robust.Client.Player;
using Robust.Shared.Audio.Midi;
using Robust.Shared.Configuration;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.StationRadio.Systems;

/// <summary>
/// Use one positional synthesizer for the closest audible radio, even when a receiver
/// and its projection are both visible. The actual instrument may be outside PVS.
/// </summary>
public sealed partial class StationRadioLiveSystem : EntitySystem
{
    [Dependency] private IPlayerManager _players = default!;
    [Dependency] private IMidiManager _midi = default!;
    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private IGameTiming _timing = default!;

    private IMidiRenderer? _renderer;
    private StationRadioLiveTrack? _current;
    private EntityUid? _receiver;
    private TimeSpan _nextCheck;
    private TimeSpan _expires;
    private byte _expression;

    public override void Initialize()
    {
        base.Initialize();
        UpdatesOutsidePrediction = true;
        SubscribeNetworkEvent<InstrumentMidiEventEvent>(OnNotes);
        SubscribeNetworkEvent<InstrumentStopMidiEvent>(OnStop);
    }

    public override void Shutdown()
    {
        Stop();
        base.Shutdown();
    }

    public void ReceiverRemoved(EntityUid receiver)
    {
        if (_receiver == receiver)
            Stop();
    }

    private void OnStop(InstrumentStopMidiEvent msg)
    {
        if (_current?.Instrument == msg.Uid)
            Stop();
    }

    private void Stop()
    {
        if (_renderer is { Disposed: false } renderer)
        {
            renderer.ClearAllEvents();
            renderer.StopAllNotes();
            renderer.Dispose();
        }

        _renderer = null;
        _current = null;
        _receiver = null;
        _expression = 0;
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_renderer == null || _timing.RealTime < _nextCheck)
            return;

        _nextCheck = _timing.RealTime + TimeSpan.FromMilliseconds(100);
        if (_timing.RealTime >= _expires || _current is not { } track || !Tune(track.Instrument))
            Stop();
    }

    private bool Tune(NetEntity instrument)
    {
        var personal = _cfg.GetCVar(PirateVars.StationRadioReceiverVolume)
                       * _cfg.GetCVar(PirateVars.StationRadioInstrumentVolume);
        if (!float.IsFinite(personal) || personal <= 0f)
            return false;

        var listener = _audio.GetListenerCoordinates();
        // A performer and nearby listeners already hear the physical instrument in the studio.
        if (TryGetEntity(instrument, out var source) &&
            TryComp<InstrumentComponent>(source, out var local) && local.IsRendererAlive &&
            (local.IsInputOpen || local.IsMidiOpen || listener.InRange(_transform.GetMapCoordinates(source.Value), 3f)))
            return false;

        if (!TryFindReceiver(listener, out var nearest, out var track, out var gain) || track.Instrument != instrument)
            return false;

        gain *= personal;
        var positional = Comp<StationRadioReceiverComponent>(nearest).PersonalListener == null;
        if (_renderer == null || _renderer.Disposed || _current?.Instrument != instrument || _renderer.Mono != positional)
        {
            Stop();
            if (_midi.GetNewRenderer(mono: positional) is not { } synth)
                return false;
            _renderer = synth;
            synth.DisablePercussionChannel = !track.AllowPercussion;
            synth.DisableProgramChangeEvent = !track.AllowProgramChange;
            synth.MidiBank = track.Bank;
            synth.MidiProgram = track.Program;
        }

        _receiver = nearest;
        _current = track;
        _renderer.TrackingEntity = nearest;
        var expression = (byte) Math.Clamp((int) MathF.Round(gain * 127f), 1, 127);
        if (expression == _expression)
            return true;

        _expression = expression;
        // MIDI controller 11 adjusts notes already sounding, unlike note-on velocity.
        for (byte channel = 0; channel < RobustMidiEvent.MaxChannels; channel++)
            _renderer.SendMidiEvent(RobustMidiEvent.ControlChange(channel, 11, expression, 0), false);
        return true;
    }

    // Two grids (for example, a docked shuttle and a station) can have independent servers.
    // Choose the nearest audible receiver before matching a packet to avoid switching synths on every note.
    internal bool TryFindReceiver(MapCoordinates listener, out EntityUid nearest, out StationRadioLiveTrack track,
        out float gain)
    {
        var best = float.MaxValue;
        gain = 0f;
        nearest = default;
        track = default;
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (receiver.Live is not { } live ||
                !receiver.Active || receiver.Volume <= 0f || live.Gain <= 0f || !_power.IsPowered(uid))
                continue;

            if (receiver.PersonalListener is { } owner)
            {
                if (owner != _players.LocalEntity || !_transform.ContainsEntity(owner, (uid, xform)))
                    continue;

                nearest = uid;
                track = live;
                gain = live.Gain * receiver.Volume * (1f - receiver.Interference * 0.7f);
                break;
            }

            var pos = _transform.GetMapCoordinates(xform);
            var range = receiver.BoostVolume ? receiver.BoostedParams.MaxDistance : receiver.DefaultParams.MaxDistance;
            if (!listener.InRange(pos, range))
                continue;

            var distance = Vector2.DistanceSquared(listener.Position, pos.Position);
            if (distance >= best)
                continue;

            nearest = uid;
            best = distance;
            track = live;
            gain = live.Gain * receiver.Volume * (1f - receiver.Interference * 0.7f);
        }

        return nearest.Valid && float.IsFinite(gain) && gain > 0f;
    }

    private void OnNotes(InstrumentMidiEventEvent msg)
    {
        if (msg.RadioMutedChannels is not { } muted || msg.MidiEvent.Length is 0 or > 60)
            return;

        if (!Tune(msg.Uid))
        {
            if (_current?.Instrument == msg.Uid)
                Stop();
            return;
        }

        // Never pass arbitrary controller messages or client-selected absolute ticks into the radio synth.
        _expires = _timing.RealTime + TimeSpan.FromSeconds(8);
        RelayNotes(_renderer!, msg.MidiEvent, muted);
    }

    internal static void RelayNotes(IMidiRenderer renderer, RobustMidiEvent[] notes, ushort muted)
    {
        foreach (var note in notes)
        {
            // Seeking sends SystemReset. Release held keys without resetting the listener's volume.
            if (note is { Status: 0xFF, Data1: 0, Data2: 0 })
                renderer.StopAllNotes();
            else if (IsRelayNote(note, muted))
                renderer.SendMidiEvent(note, false);
        }
    }

    public static bool IsRelayNote(RobustMidiEvent note, ushort muted = 0)
    {
        if (note.Data1 > 127 || note.Data2 > 127)
            return false;

        return note.MidiCommand switch
        {
            // A zero-velocity note-on releases a key, including on channels just muted.
            RobustMidiCommand.NoteOn => note.Velocity == 0 || (muted & (1 << note.Channel)) == 0,
            RobustMidiCommand.NoteOff or RobustMidiCommand.ProgramChange => true,
            RobustMidiCommand.SystemMessage => note.Control == 0x0B,
            _ => false,
        };
    }
}
