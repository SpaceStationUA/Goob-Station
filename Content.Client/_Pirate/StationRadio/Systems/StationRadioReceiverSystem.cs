// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using System.Linq;
using Content.Shared._Pirate.CCVars;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared._Pirate.StationRadio.Systems;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Client.Audio;
using Robust.Client.Player;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Configuration;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.StationRadio.Systems;

public sealed partial class StationRadioReceiverSystem : SharedStationRadioReceiverSystem
{
    private const float StaticGain = 0.6f;

    private const float MaxWaver = 0.7f;

    [Dependency] private IConfigurationManager _cfg = default!;
    [Dependency] private AudioSystem _audio = default!;
    [Dependency] private StationRadioLiveSystem _live = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IPlayerManager _playerManager = default!;

    private EntityUid? _personal;

    public StationRadioReceiverComponent? PersonalReceiver =>
        _personal is { } uid && TryComp<StationRadioReceiverComponent>(uid, out var radio) &&
        radio.PersonalListener is { } owner && owner == _playerManager.LocalEntity &&
        _transform.ContainsEntity(owner, uid) ? radio : null;

    protected override void OnReceiverMapInit(Entity<StationRadioReceiverComponent> ent, ref MapInitEvent args) =>
        UpdateGain(ent);

    [SubscribeLocalEvent]
    private void OnComponentShutdown(Entity<StationRadioReceiverComponent> ent, ref ComponentShutdown args)
    {
        if (_personal == ent.Owner)
            _personal = null;

        _live.ReceiverRemoved(ent.Owner);
        foreach (var (stream, _) in ent.Comp.Streams.Values)
            EndStream(stream);

        ent.Comp.Streams.Clear();
        ent.Comp.StaticStream = EndStream(ent.Comp.StaticStream);
    }

    [SubscribeLocalEvent]
    private void AfterHandleReceiverState(Entity<StationRadioReceiverComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        var playerSession = _playerManager.LocalSession;
        if (playerSession == null)
            return;

        var comp = ent.Comp;

        if (comp.PersonalListener is { } listener)
        {
            if (listener != playerSession.AttachedEntity)
                return;

            _personal = ent.Owner;
        }

        var restart = comp.BoostVolume != comp.BoostVolumePrev;
        comp.BoostVolumePrev = comp.BoostVolume;

        foreach (var (source, (stream, playing)) in comp.Streams.ToArray())
        {
            if (!restart && comp.Tracks.TryGetValue(source, out var track) && track.SamePlayback(playing))
                continue;

            EndStream(stream);
            comp.Streams.Remove(source);
        }

        EntityUid? Play(SoundSpecifier sound, AudioParams parameters) =>
            comp.PersonalListener != null
                ? _audio.PlayGlobal(sound, Filter.Local(), false, parameters)?.Entity
                : _audio.PlayEntity(sound, playerSession, ent, parameters)?.Entity;

        var muteParam = (comp.BoostVolume ? comp.BoostedParams : comp.DefaultParams).WithVolume(0f);
        foreach (var (source, track) in comp.Tracks)
        {
            if (comp.Streams.ContainsKey(source))
                continue;

            if (Play(track.Sound, muteParam) is not { } stream)
                continue;

            if (TryComp<AudioComponent>(stream, out var audio))
                _audio.SetPlaybackPosition((stream, audio), (float) (_timing.CurTime - track.StartTime).TotalSeconds);

            comp.Streams[source] = (stream, track);
        }

        if (restart || comp.Interference <= 0f)
            comp.StaticStream = EndStream(comp.StaticStream);

        if (comp.Interference > 0f && comp.StaticStream == null)
            comp.StaticStream = Play(comp.StaticSound, muteParam.WithLoop(true));

        UpdateGain(ent);
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        var query = EntityQueryEnumerator<StationRadioReceiverComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Interference > 0f || comp.PersonalListener != null)
                UpdateGain((uid, comp));
        }
    }

    private void UpdateGain(Entity<StationRadioReceiverComponent> ent)
    {
        var comp = ent.Comp;
        var gain = GetGain(comp, _power.IsPowered(ent.Owner));
        // Global PDA audio has no positional parent for StationRadioReceiverVolumeSystem.
        if (comp.PersonalListener != null)
            gain *= comp == PersonalReceiver ? _cfg.GetCVar(PirateVars.StationRadioReceiverVolume) : 0f;

        var music = gain * InterferenceWaver(ent, comp.Interference);

        foreach (var (source, (stream, _)) in comp.Streams)
        {
            if (!TryComp<AudioComponent>(stream, out var audio))
                continue;

            var trackGain = comp.Tracks.TryGetValue(source, out var track) ? track.Gain : 0f;
            _audio.SetGain(stream, music * trackGain, audio);
        }

        if (TryComp<AudioComponent>(comp.StaticStream, out var hiss))
        {
            _audio.SetGain(comp.StaticStream, gain * comp.Interference * StaticGain, hiss);
        }
    }

    /// <summary>
    /// Calculates a time-varying attenuation factor for interference.
    /// </summary>
    private float InterferenceWaver(EntityUid uid, float interference)
    {
        if (interference <= 0f)
            return 1f;

        var t = (float) _timing.RealTime.TotalSeconds;
        var phase = uid.Id * 1.618f;
        var fade = 0.5f + (0.5f * MathF.Sin((t * 5.3f) + phase) * MathF.Sin((t * 1.7f) + (phase * 0.5f)));
        return 1f - (MaxWaver * interference * fade);
    }

    private EntityUid? EndStream(EntityUid? uid)
    {
        if (TryComp<AudioComponent>(uid, out var audioComponent))
            audioComponent.StopPlaying();
        return _audio.Stop(uid, audioComponent);
    }

    protected override void OnPowerChanged(Entity<StationRadioReceiverComponent> ent, ref PowerChangedEvent args) =>
        UpdateGain(ent);
}
