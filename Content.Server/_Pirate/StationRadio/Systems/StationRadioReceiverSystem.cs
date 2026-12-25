// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Content.Shared._Pirate.ZLevels.Core.EntitySystems;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared._Pirate.StationRadio.Events;
using Content.Shared._Pirate.StationRadio.Systems;
using Content.Shared.DeviceLinking;
using Content.Shared.Radio.Components;
using Content.Shared.Radio.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Audio;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StationRadio.Systems;

public sealed partial class StationRadioReceiverSystem : SharedStationRadioReceiverSystem
{

    [Dependency] private CESharedZLevelsSystem _zLevels = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedPopupSystem _popupSystem = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedRadioDeviceSystem _radioDevice = default!;

    internal bool ReceivesFrom(EntityUid receiver, TransformComponent xform, EntityUid server, CEZGridCoverage coverage) =>
        !IsProjection(receiver) && _zLevels.IsInCoverage(coverage, receiver, xform) &&
        (!TryComp<PdaRadioCartridgeComponent>(receiver, out var cartridge) || cartridge.Server == server);

    protected override void OnReceiverMapInit(Entity<StationRadioReceiverComponent> ent, ref MapInitEvent args)
    {
        if (ent.Comp.PersonalListener != null || IsProjection(ent.Owner) || !TryGetPoweredGridServer(ent.Owner, out var server)
            || !TryComp<StationRadioServerComponent>(server, out var serverComp))
            return;

        TuneReceiver(ent, serverComp);
        _nextProjectionScan = 0f;
    }

    internal void TuneReceiver(Entity<StationRadioReceiverComponent> receiver, StationRadioServerComponent? server)
    {
        SetTracks(receiver,
            server == null || server.MusicMuted ? new() : GetNetTracks(server),
            server?.Interference ?? 0f,
            server == null ? null : GetLiveTrack(server),
            server?.StudioStream ?? 0);
    }

    protected override void OnServerPowerChanged(Entity<StationRadioServerComponent> ent, ref PowerChangedEvent args)
    {
        if (Transform(ent.Owner).Anchored)
            SyncReceivers(ent);
    }

    protected override void OnServerTerminating(Entity<StationRadioServerComponent> ent, ref EntityTerminatingEvent args)
    {
        if (Transform(ent.Owner).Anchored)
            StopAllReceivers(ent.Owner);
    }

    protected override void OnRigTerminating(Entity<RadioRigComponent> ent, ref EntityTerminatingEvent args)
    {
        // Other rigs on this server can keep playing. Disconnected sources pause on their next update.
        StopTrack(ent.Owner);
    }

    [SubscribeLocalEvent]
    private void OnVolumeMessage(Entity<StationRadioReceiverComponent> ent, ref StationRadioReceiverVolumeMessage args) =>
        SetVolume(ent, args.Volume);

    [SubscribeLocalEvent]
    private void OnPowerMessage(Entity<StationRadioReceiverComponent> ent, ref StationRadioReceiverPowerMessage args)
    {
        ent.Comp.Active = !ent.Comp.Active;
        Dirty(ent);
        _nextProjectionScan = 0f;

        if (HasComp<RadioSpeakerComponent>(ent.Owner))
            _radioDevice.SetSpeakerEnabled(ent.Owner, args.Actor, ent.Comp.Active, quiet: true);
    }

    /// <summary>
    /// Turns the radio's own volume knob.
    /// </summary>
    public void SetVolume(Entity<StationRadioReceiverComponent> ent, float volume)
    {
        if (!float.IsFinite(volume))
            return;

        if (ent.Comp.Volume <= 0f && volume > 0f)
            _nextProjectionScan = 0f;

        ent.Comp.Volume = Math.Clamp(volume, 0f, 1f);
        Dirty(ent);
    }

    /// <summary>
    /// Starts broadcasting a sound from the given source, replacing whatever that source played before.
    /// </summary>
    public void PlayTrack(Entity<StationRadioServerComponent> server, EntityUid source, SoundPathSpecifier sound, TimeSpan? startTime = null)
    {
        server.Comp.Tracks[source] = new StationRadioTrack(sound, startTime ?? _timing.CurTime);
        SyncReceivers(server);
    }

    /// <summary>
    /// Stops whatever the source broadcasts, on any server.
    /// </summary>
    public void StopTrack(EntityUid source)
    {
        var query = EntityQueryEnumerator<StationRadioServerComponent>();
        while (query.MoveNext(out var server, out var serverComp))
        {
            if (serverComp.Tracks.Remove(source))
                SyncReceivers((server, serverComp));
        }
    }

    /// <summary>
    /// Pushes the server's tracks to every receiver on its grid, or silences them if the server can't broadcast.
    /// </summary>
    public void SyncReceivers(Entity<StationRadioServerComponent> server)
    {
        var serverXform = Transform(server);
        var coverage = _zLevels.GetGridCoverage(server, serverXform);
        var broadcasting = serverXform.Anchored && _power.IsPowered(server.Owner);
        var tracks = broadcasting && !server.Comp.MusicMuted
            ? GetNetTracks(server.Comp)
            : new Dictionary<NetEntity, StationRadioTrack>();
        var live = broadcasting ? GetLiveTrack(server.Comp) : null;
        var interference = broadcasting ? server.Comp.Interference : 0f;

        var query = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var receiver, out var receiverComp, out var receiverXform))
        {
            if (!ReceivesFrom(receiver, receiverXform, server.Owner, coverage))
                continue;

            SetTracks((receiver, receiverComp), tracks, interference, live, broadcasting ? server.Comp.StudioStream : 0);
        }

        var ev = new StationRadioTracksChangedEvent();
        RaiseLocalEvent(server, ref ev);
    }

    public void StopAllReceivers(EntityUid uid)
    {
        var coverage = _zLevels.GetGridCoverage(uid);

        var stopQuery = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (stopQuery.MoveNext(out var receiver, out var receiverComp, out var receiverXform))
        {
            if (!ReceivesFrom(receiver, receiverXform, uid, coverage))
                continue;

            SetTracks((receiver, receiverComp), new Dictionary<NetEntity, StationRadioTrack>(), 0f);
        }
    }

    private static StationRadioLiveTrack? GetLiveTrack(StationRadioServerComponent server)
    {
        if (server.MusicMuted || server.Live is not { } live)
            return null;

        return live with { Gain = server.LiveGain * server.MasterGain };
    }

    private void SetTracks(Entity<StationRadioReceiverComponent> receiver, Dictionary<NetEntity, StationRadioTrack> tracks,
        float interference, StationRadioLiveTrack? live = null, uint studioStream = 0)
    {
        if (receiver.Comp.StudioStream == studioStream && receiver.Comp.Live == live && receiver.Comp.Tracks.Count == tracks.Count
            && !tracks.Except(receiver.Comp.Tracks).Any()
            && MathHelper.CloseTo(receiver.Comp.Interference, interference))
            return;

        if (receiver.Comp.Tracks.Count == 0 && receiver.Comp.Interference <= 0f)
            _nextProjectionScan = 0f;

        receiver.Comp.Live = live;
        receiver.Comp.StudioStream = studioStream;
        receiver.Comp.Interference = interference;
        receiver.Comp.Tracks = new Dictionary<NetEntity, StationRadioTrack>(tracks);
        Dirty(receiver);
    }

    private Dictionary<NetEntity, StationRadioTrack> GetNetTracks(StationRadioServerComponent comp) =>
        comp.Tracks
            .Where(pair => Exists(pair.Key))
            .ToDictionary(pair => GetNetEntity(pair.Key), pair => pair.Value with { Gain = GetTrackGain(comp, pair.Key) * comp.MasterGain });

    /// <summary>
    /// Mixer volume of a broadcast source, full volume unless the mixer turned it down.
    /// </summary>
    public static float GetSourceGain(StationRadioServerComponent comp, EntityUid source) =>
        comp.SourceGains.GetValueOrDefault(source, 1f);

    /// <summary>
    /// Mixer volume of a track before the master fader: its source's fader, and for a recorder playing a tape
    /// also the recorder's own fader, so a whole replay can be turned down at once.
    /// </summary>
    public float GetTrackGain(StationRadioServerComponent comp, EntityUid source)
    {
        var gain = GetSourceGain(comp, source);
        if (TryComp<BroadcastRecorderChannelComponent>(source, out var channel))
            gain *= GetSourceGain(comp, channel.Recorder);

        return gain;
    }

    /// <summary>
    /// Resolves whether Radio Rig is linked to a Radio Server that is powered and whether it can broadcast.
    /// </summary>
    public bool TryGetPoweredGridServer(EntityUid uid, [NotNullWhen(true)]out EntityUid? server) =>
        TryGetGridServer(uid, out server) && _power.IsPowered(server.Value);

    /// <summary>
    /// Resolves the current radio server on the entities grid
    /// </summary>
    public bool TryGetGridServer(EntityUid uid, [NotNullWhen(true)]out EntityUid? server)
    {
        server = null;

        var coverage = _zLevels.GetGridCoverage(uid);
        var query = EntityQueryEnumerator<StationRadioServerComponent>();

        while (query.MoveNext(out var serverUid, out var _))
        {
            var serverXform = Transform(serverUid);
            if (!_zLevels.IsInCoverage(coverage, serverUid, serverXform) || !serverXform.Anchored)
                continue;
            server = serverUid;
            return true;
        }
        return false;
    }

    public bool TryGetLinkedPoweredServer(EntityUid uid, out EntityUid server) =>
        TryGetLinkedServer(uid, out server, true);

    /// <summary>
    /// The rig has its own player. Other decks and mixers connect to that rig through a source port.
    /// </summary>
    public bool TryGetLinkedServer(EntityUid uid, out EntityUid server, bool powered = false)
    {
        if (HasComp<RadioRigComponent>(uid))
            return TryGetRigServer(uid, out server, powered);

        server = default;
        if (!TryComp<DeviceLinkSourceComponent>(uid, out var source))
            return false;

        foreach (var linked in source.LinkedPorts.Keys)
        {
            if (HasComp<StationRadioServerComponent>(linked) && (!powered || CanBroadcast(linked)))
            {
                server = linked;
                return true;
            }

            if (HasComp<RadioRigComponent>(linked) && TryGetRigServer(linked, out server, powered))
                return true;
        }
        return false;
    }

    private bool TryGetRigServer(EntityUid rig, out EntityUid server, bool powered)
    {
        server = default;
        if (!TryComp<DeviceLinkSinkComponent>(rig, out var sink) || powered && !_power.IsPowered(rig))
            return false;

        foreach (var linked in sink.LinkedSources)
        {
            if (!HasComp<StationRadioServerComponent>(linked) || powered && !CanBroadcast(linked))
                continue;

            server = linked;
            return true;
        }
        return false;
    }

    private bool CanBroadcast(EntityUid server) => Transform(server).Anchored && _power.IsPowered(server);

    protected override void OnAnchorStateChanged(Entity<StationRadioServerComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored)
        {
            if (TryGetGridServer(ent.Owner, out var other) && TryComp<StationRadioServerComponent>(other, out var otherComp))
                SyncReceivers((other.Value, otherComp));
            else
                StopAllReceivers(ent.Owner);
            return;
        }

        var coverage = _zLevels.GetGridCoverage(ent.Owner);
        var c = 0;
        var query = EntityQueryEnumerator<StationRadioServerComponent>();
        foreach (var server in query)
        {
            var entXform = Transform(server);
            if (entXform.Anchored && _zLevels.IsInCoverage(coverage, server, entXform))
                c++;

            if (c > 1)
            {
                _transform.Unanchor(ent.Owner);
                _popupSystem.PopupEntity(Loc.GetString("station-radio-server-cancelled-anchor"), ent.Owner, PopupType.Medium);
                return;
            }
        }

        SyncReceivers(ent);
    }
}
