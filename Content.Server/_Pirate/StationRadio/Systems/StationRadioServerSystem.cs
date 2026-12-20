// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Content.Shared._Pirate.ZLevels.Core.EntitySystems;
using System.Linq;
using Content.Server._Pirate.Objectives.Operations;
using Content.Server.Radio;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared._Pirate.StationRadio.Events;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Emp;
using Content.Shared.Ghost;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Robust.Server.Player;
using Robust.Shared.Map;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StationRadio.Systems;

public sealed partial class StationRadioServerSystem : EntitySystem
{
    [Dependency] private BroadcastRecorderSystem _recorder = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private IPlayerManager _player = default!;
    [Dependency] private CESharedZLevelsSystem _zLevels = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private SharedCargoSystem _cargo = default!;
    [Dependency] private SharedPopupSystem _popup = default!;
    [Dependency] private SharedPowerReceiverSystem _power = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private StationSystem _station = default!;
    [Dependency] private StationRadioReceiverSystem _stationRadio = default!;
    [Dependency] private VinylPlayerSystem _vinylPlayer = default!;

    private const float InterferenceStep = 0.05f;

    private const float GarbleChance = 0.35f;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationRadioServerComponent, StationRadioSpeechEvent>(OnRadioSpoke);
        SubscribeLocalEvent<BroadcastRecorderComponent, StationRadioSpeechEvent>(OnTapeSpoke);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<StationRadioServerComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            Refresh((uid, comp));

            if (now >= comp.NextAdvertSample)
            {
                comp.NextAdvertSample = now + comp.AdvertSampleInterval;
                SampleAdverts((uid, comp));
            }

            if (now < comp.NextListenerCount)
                continue;

            comp.NextListenerCount = now + comp.ListenerCountInterval;
            var listeners = CountListeners((uid, comp));
            if (listeners == comp.Listeners)
                continue;

            comp.Listeners = listeners;
            var ev = new StationRadioTracksChangedEvent();
            RaiseLocalEvent(uid, ref ev);
        }
    }

    /// <summary>
    /// Works out whether music is muted and how disturbed the broadcast is, and tells the radios if that changed.
    /// </summary>
    public void Refresh(Entity<StationRadioServerComponent> ent)
    {
        var comp = ent.Comp;
        var now = _timing.CurTime;

        var musicMuted = comp.MusicCut || now < comp.MusicMutedUntil;

        var interference = 0f;
        if (comp.InterferenceCut)
            interference = comp.WireInterference;
        if (now < comp.InterferenceUntil)
            interference = MathF.Max(interference, comp.BurstInterference);
        if (TryComp<DamageableComponent>(ent, out var damageable))
        {
            var damage = damageable.TotalDamage.Float();
            var fraction = (damage - comp.DamageInterferenceStart) / (comp.DamageInterferenceFull - comp.DamageInterferenceStart);
            interference = MathF.Max(interference, Math.Clamp(fraction, 0f, 1f) * comp.DamageInterference);
        }

        interference = MathF.Round(interference / InterferenceStep) * InterferenceStep;

        if (musicMuted == comp.MusicMuted && MathHelper.CloseTo(interference, comp.Interference))
            return;

        comp.MusicMuted = musicMuted;
        comp.Interference = interference;
        _stationRadio.SyncReceivers(ent);
    }

    [SubscribeLocalEvent]
    private void OnEmpPulse(Entity<StationRadioServerComponent> ent, ref EmpPulseEvent args)
    {
        args.Affected = true;
        var until = _timing.CurTime + args.Duration;
        if (until > ent.Comp.InterferenceUntil)
            ent.Comp.InterferenceUntil = until;

        Refresh(ent);
    }

    [SubscribeLocalEvent]
    private void OnRadioSendAttempt(Entity<StationRadioServerComponent> ent, ref RadioSendAttemptEvent args)
    {
        // A voice fader at zero mutes the host completely, chat included.
        if (!Transform(ent).Anchored || !_power.IsPowered(ent.Owner) || IsMicrophoneMuted(ent.Comp) || ent.Comp.VoiceGain <= 0f)
            args.Cancelled = true;
    }

    public bool IsMicrophoneMuted(StationRadioServerComponent comp) =>
        comp.MicrophoneCut || _timing.CurTime < comp.MicrophoneMutedUntil;

    /// <summary>
    /// Breaks up a message heard through a disturbed radio: some letters are lost to static.
    /// </summary>
    public static string Garble(string message, float interference, IRobustRandom random)
    {
        if (interference <= 0f)
            return message;

        var chance = GarbleChance * interference;
        var chars = message.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            if (char.IsLetterOrDigit(chars[i]) && random.Prob(chance))
                chars[i] = '~';
        }

        return new string(chars);
    }

    // Pirate represents recorded and live speech through radio chat. Keep the existing
    // speaker's chat pipeline and language handling, with a quieter range below half gain.
    public bool TryRelayVoice(StationRadioReceiverComponent receiver, EntityUid source, ref string message, ref bool speakNormally)
    {
        var gain = receiver.Volume;
        if (HasComp<BroadcastRecorderComponent>(source))
        {
            if (!_stationRadio.TryGetLinkedPoweredServer(source, out var linked)
                || !TryComp<StationRadioServerComponent>(linked, out var studio))
                return false;

            gain *= StationRadioReceiverSystem.GetSourceGain(studio, source) * studio.MasterGain * studio.VoiceGain;
        }
        else if (TryComp<StationRadioServerComponent>(source, out var server))
            gain *= server.VoiceGain;

        if (!receiver.Active || gain <= 0f)
            return false;

        speakNormally &= gain >= 0.5f;
        message = Garble(message, receiver.Interference, _random);
        return true;
    }

    #region Listeners

    /// <summary>
    /// Count each listener once, even when a PDA and a speaker play the same broadcast.
    /// </summary>
    public int CountListeners(Entity<StationRadioServerComponent> server)
    {
        var coverage = _zLevels.GetGridCoverage(server);
        if (!coverage.HasGrid || !_power.IsPowered(server.Owner))
            return 0;

        var radios = new List<(MapCoordinates Coords, float Range)>();
        var personal = new HashSet<EntityUid>();
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (_stationRadio.IsProjection(uid)
                || !_zLevels.IsInCoverage(coverage, uid, xform)
                || !receiver.Active
                || receiver.Volume <= 0f
                || !_power.IsPowered(uid))
                continue;

            if (receiver.PersonalListener is { } owner)
            {
                if (_transform.ContainsEntity(owner, uid))
                    personal.Add(owner);
                continue;
            }

            var param = receiver.BoostVolume ? receiver.BoostedParams : receiver.DefaultParams;
            radios.Add((_transform.GetMapCoordinates(uid, xform), param.MaxDistance));
        }

        if (radios.Count == 0 && personal.Count == 0)
            return 0;

        var count = 0;
        foreach (var session in _player.Sessions)
        {
            if (session.AttachedEntity is not { } listener
                || !Exists(listener)
                || HasComp<GhostComponent>(listener)
                || _mobState.IsDead(listener))
                continue;

            if (personal.Contains(listener))
            {
                count++;
                continue;
            }

            var coords = _transform.GetMapCoordinates(listener);
            foreach (var (radio, range) in radios)
            {
                if (radio.MapId != coords.MapId || (radio.Position - coords.Position).Length() > range)
                    continue;

                count++;
                break;
            }
        }

        return count;
    }

    #endregion

    #region Adverts

    private const float SpeechCharsPerSecond = 14f;

    private static readonly TimeSpan MinSpeech = TimeSpan.FromSeconds(1.5);
    private static readonly TimeSpan MaxSpeech = TimeSpan.FromSeconds(15);

    private const float MinAdvertQuality = 0.05f;

    private void OnRadioSpoke(Entity<StationRadioServerComponent> ent, ref StationRadioSpeechEvent args)
    {
        _recorder.RecordSpeech(ent, args);
        MarkSpeech(ent.Comp, args.Text);
    }

    private void OnTapeSpoke(Entity<BroadcastRecorderComponent> ent, ref StationRadioSpeechEvent args)
    {
        // Replayed speech competes with adverts, but must not feed back into the recorder.
        if (_stationRadio.TryGetLinkedPoweredServer(ent, out var linked) &&
            TryComp<StationRadioServerComponent>(linked, out var server))
            MarkSpeech(server, args.Text);
    }

    private void MarkSpeech(StationRadioServerComponent server, string text)
    {
        var length = TimeSpan.FromSeconds(text.Length / SpeechCharsPerSecond);
        length = length < MinSpeech ? MinSpeech : length > MaxSpeech ? MaxSpeech : length;
        var until = _timing.CurTime + length;
        if (until > server.VoiceOnAirUntil)
            server.VoiceOnAirUntil = until;
    }

    private void SampleAdverts(Entity<StationRadioServerComponent> server)
    {
        var comp = server.Comp;
        var now = _timing.CurTime;

        foreach (var disc in comp.AdvertAirtime.Keys.ToArray())
        {
            if (TerminatingOrDeleted(disc))
                comp.AdvertAirtime.Remove(disc);
        }

        var music = comp.MusicMuted ? 0f : comp.MasterGain;
        var voice = now < comp.VoiceOnAirUntil ? comp.VoiceGain : 0f;
        foreach (var (source, _) in comp.Tracks)
        {
            if (AdvertOf(source) is not { } advert)
                continue;

            var advertGain = music * _stationRadio.GetTrackGain(comp, source);
            var overlap = voice;
            foreach (var (other, _) in comp.Tracks)
            {
                if (other != source)
                    overlap += music * _stationRadio.GetTrackGain(comp, other);
            }

            var quality = advertGain * (1f - Math.Clamp(overlap, 0f, 1f));
            var (score, samples) = comp.AdvertAirtime.GetValueOrDefault(advert);
            comp.AdvertAirtime[advert] = (score + quality, samples + 1);
        }
    }

    private EntityUid? AdvertOf(EntityUid source)
    {
        if (!TryComp<VinylPlayerComponent>(source, out var player) || !player.Playing)
            return null;

        var disc = _vinylPlayer.GetCurrentDisc((source, player));
        return HasComp<RadioAdvertComponent>(disc) ? disc : null;
    }

    [SubscribeLocalEvent]
    private void OnAdvertFinished(Entity<RadioAdvertComponent> ent, ref VinylFinishedEvent args)
    {
        if (!TryComp<VinylPlayerComponent>(args.Player, out var player)
            || player.Standalone
            || !_stationRadio.TryGetLinkedPoweredServer(args.Player, out var serverUid)
            || !TryComp<StationRadioServerComponent>(serverUid, out var server)
            || server.MusicMuted)
            return;

        var now = _timing.CurTime;
        var (score, samples) = server.AdvertAirtime.GetValueOrDefault(ent);
        server.AdvertAirtime.Remove(ent);

        if (player.Resumed)
        {
            _popup.PopupEntity(Loc.GetString("radio-advert-popup-interrupted"), args.Player, PopupType.Small);
            return;
        }

        if (_station.GetOwningStation(serverUid) is not { } station)
            return;

        // Contract discs use their own interval and never consume commercial airtime or pay service.
        var campaign = HasComp<ContractAdvertComponent>(ent);
        var advert = MetaData(ent).EntityPrototype?.ID ?? Name(ent);
        var payouts = EnsureComp<StationRadioPayoutsComponent>(station);
        if (!campaign && payouts.LastAdvertPaid is { } lastPaid && now - lastPaid < server.AdGlobalCooldown)
        {
            var left = server.AdGlobalCooldown - (now - lastPaid);
            _popup.PopupEntity(Loc.GetString("radio-advert-popup-too-soon", ("minutes", (int) Math.Ceiling(left.TotalMinutes))),
                args.Player,
                PopupType.Small);
            return;
        }

        if (!campaign && payouts.AdsPaid.TryGetValue(advert, out var paidAt) && now - paidAt < server.AdCooldown)
        {
            _popup.PopupEntity(Loc.GetString("radio-advert-popup-repeat"), args.Player, PopupType.Small);
            return;
        }

        var quality = samples > 0 ? score / samples : 0f;
        if (quality < MinAdvertQuality)
        {
            _popup.PopupEntity(Loc.GetString("radio-advert-popup-drowned"), args.Player, PopupType.Small);
            return;
        }

        server.Listeners = CountListeners((serverUid, server));
        if (server.Listeners == 0)
        {
            _popup.PopupEntity(Loc.GetString("radio-advert-popup-no-listeners"), args.Player, PopupType.Small);
            return;
        }

        if (campaign)
        {
            var broadcast = new ContractBroadcastEvent(station, args.Player);
            RaiseLocalEvent(ent.Owner, ref broadcast);
            return;
        }

        if (!TryComp<StationBankAccountComponent>(station, out var bank) ||
            !_cargo.TryGetAccount((station, bank), ent.Comp.Account, out var balance))
            return;

        var full = Math.Min(server.Listeners * ent.Comp.RewardPerListener, ent.Comp.MaxReward);
        var reward = Math.Min((int) MathF.Round(full * quality), int.MaxValue - Math.Max(0, balance));
        _cargo.UpdateBankAccount((station, bank), reward, ent.Comp.Account);
        payouts.AdsPaid[advert] = now;
        payouts.LastAdvertPaid = now;

        _popup.PopupEntity(Loc.GetString("radio-advert-popup-paid",
                ("reward", reward),
                ("listeners", server.Listeners),
                ("quality", (int) MathF.Round(quality * 100))),
            args.Player,
            PopupType.Medium);
    }

    #endregion
}
