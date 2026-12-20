// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.VoiceChat;
using Content.Server._Pirate.StationRadio.Systems;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Interaction;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Robust.Server.Player;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.Radio;

public sealed class RadioStudioSystem : EntitySystem
{
    [Dependency] private readonly VoiceChatManager _web = default!;
    [Dependency] private readonly StationRadioReceiverSystem _radio = default!;
    [Dependency] private readonly StationRadioServerSystem _transmitter = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IServerNetManager _net = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private sealed class Studio(EntityUid mixer, EntityUid actor, ICommonSession host, RadioStudioFeed feed, TimeSpan created)
    {
        public readonly EntityUid Mixer = mixer;
        public readonly EntityUid Actor = actor;
        public readonly ICommonSession Host = host;
        public readonly RadioStudioFeed Feed = feed;
        public readonly TimeSpan Created = created;
        public readonly RadioStudioMixer Mix = new();
        public readonly List<INetChannel> Audience = [];
        public TimeSpan NextScan;
        public TimeSpan LastFrame;
        public ushort Sequence;
    }

    private readonly Dictionary<EntityUid, Studio> _studios = new();
    private readonly List<(MapCoordinates Position, float Range)> _speakers = [];
    private readonly HashSet<EntityUid> _personalListeners = [];
    private uint _streamId;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationRadioMixerComponent, RadioStudioRequest>(OnOpen);
    }

    private bool IsActivePlayer(EntityUid actor, ICommonSession session) =>
        session.Status == SessionStatus.InGame && session.AttachedEntity == actor &&
        !TerminatingOrDeleted(actor) && _mobs.IsAlive(actor);

    private bool TryGetTransmitter(EntityUid mixer, EntityUid actor, out EntityUid server)
    {
        server = default;
        return TryComp<StationRadioMixerComponent>(mixer, out var desk) &&
               (!desk.RequiresPower || _power.IsPowered(mixer)) &&
               _interaction.InRangeAndAccessible(actor, mixer) &&
               _radio.TryGetLinkedPoweredServer(mixer, out server);
    }

    private void OnOpen(Entity<StationRadioMixerComponent> mixer, ref RadioStudioRequest args)
    {
        if (OpenStudio(mixer.Owner, args.Actor) is { } link)
            _ui.ServerSendUiMessage(mixer.Owner, StationRadioMixerUiKey.Key, link, args.Actor);
    }

    public RadioStudioLink? OpenStudio(EntityUid mixer, EntityUid actor)
    {
        if (!_players.TryGetSessionByEntity(actor, out var session) || !IsActivePlayer(actor, session))
        {
            _popup.PopupEntity(Loc.GetString("radio-studio-unavailable"), mixer, actor);
            return null;
        }

        if (!TryGetTransmitter(mixer, actor, out var server))
        {
            _popup.PopupEntity(Loc.GetString("station-radio-mixer-no-server"), mixer, actor);
            return null;
        }

        var now = _timing.RealTime;
        if (_studios.TryGetValue(server, out var current) && current.Host != session && !current.Feed.Ended)
        {
            _popup.PopupEntity(Loc.GetString("radio-studio-busy"), mixer, actor);
            return null;
        }

        foreach (var (id, old) in _studios)
        {
            if (id != server && old.Host != session)
                continue;
            if (now - old.Created < TimeSpan.FromSeconds(2))
                return null;
            Stop(id, old);
        }

        if (_web.OpenStudio(out var link) is not { } feed)
        {
            _popup.PopupEntity(Loc.GetString("radio-studio-unavailable"), mixer, actor);
            return null;
        }

        _studios.Add(server, new Studio(mixer, actor, session, feed, now));
        return link;
    }

    private void Stop(EntityUid id, Studio studio)
    {
        _studios.Remove(id);
        _web.CloseStudio(studio.Feed);
        if (!TerminatingOrDeleted(id) && TryComp<StationRadioServerComponent>(id, out var server))
            SetStream(id, server, 0);
    }

    private void SetStream(EntityUid id, StationRadioServerComponent server, uint stream)
    {
        if (server.StudioStream == stream)
            return;
        server.StudioStream = stream;
        if (Transform(id).Anchored)
            _radio.SyncReceivers((id, server));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.RealTime;
        foreach (var (id, studio) in _studios)
        {
            if (studio.Feed.Ended || !IsActivePlayer(studio.Actor, studio.Host) ||
                !TryGetTransmitter(studio.Mixer, studio.Actor, out var linked) || linked != id ||
                !TryComp<StationRadioServerComponent>(id, out var server))
            {
                Stop(id, studio);
                continue;
            }

            if (server.StudioStream != 0 && now - studio.LastFrame > TimeSpan.FromSeconds(0.6))
                SetStream(id, server, 0);

            for (var i = 0; i < 10 && studio.Feed.TryRead(out var packet); i++)
            {
                var voice = _transmitter.IsMicrophoneMuted(server) ? 0f : server.VoiceGain;
                var music = server.MusicMuted ? 0f : 1f;
                if (server.MasterGain <= 0 || music == 0 && (voice == 0 || packet.Length == RadioStudioFeed.LaneBytes))
                {
                    SetStream(id, server, 0);
                    continue;
                }

                if (server.StudioStream == 0)
                {
                    SetStream(id, server, ++_streamId);
                    studio.NextScan = now;
                }

                studio.LastFrame = now;
                if (now >= studio.NextScan)
                {
                    FindAudience(studio, server.StudioStream);
                    studio.NextScan = now + TimeSpan.FromSeconds(0.2);
                }

                studio.Audience.RemoveAll(static channel => !channel.IsConnected);
                if (studio.Audience.Count == 0)
                    continue;

                _net.ServerSendToMany(new MsgRadioStudioFrame
                {
                    Stream = server.StudioStream,
                    Sequence = studio.Sequence++,
                    Payload = studio.Mix.Mix(packet, music, voice, server.MasterGain),
                }, studio.Audience);
            }
        }
    }

    private void FindAudience(Studio studio, uint stream)
    {
        studio.Audience.Clear();
        _speakers.Clear();
        _personalListeners.Clear();
        var radios = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (radios.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (receiver.StudioStream != stream || !receiver.Active || receiver.Volume <= 0 || !_power.IsPowered(uid))
                continue;

            if (receiver.PersonalListener is { } owner)
            {
                if (_transform.ContainsEntity(owner, uid))
                    _personalListeners.Add(owner);
                continue;
            }

            var range = receiver.BoostVolume ? receiver.BoostedParams.MaxDistance : receiver.DefaultParams.MaxDistance;
            _speakers.Add((_transform.GetMapCoordinates(xform), range));
        }

        foreach (var session in _players.Sessions)
        {
            // The host can monitor music in the studio without hearing their own delayed microphone.
            if (session == studio.Host || session.Status != SessionStatus.InGame ||
                session.AttachedEntity is not { } uid || !TryComp<TransformComponent>(uid, out var xform))
                continue;

            if (_personalListeners.Contains(uid))
            {
                studio.Audience.Add(session.Channel);
                continue;
            }

            var listener = _transform.GetMapCoordinates(xform);
            foreach (var speaker in _speakers)
            {
                if (!listener.InRange(speaker.Position, speaker.Range))
                    continue;
                studio.Audience.Add(session.Channel);
                break;
            }
        }
    }

    public override void Shutdown()
    {
        foreach (var studio in _studios.Values)
            _web.CloseStudio(studio.Feed);
        _studios.Clear();
        base.Shutdown();
    }
}
