// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Instruments;
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Instruments;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StationRadio.Systems;

/// <summary>The instrument belongs to the musician. The radio does not take it out of their hands.</summary>
[RegisterComponent]
public sealed partial class StationRadioInputComponent : Component
{
    public EntityUid Mixer;
    public EntityUid Server;
    public EntityUid Musician;
    public bool Handheld;
    public TimeSpan ResetAt;
    public int Sent;
}

public sealed class StationRadioLiveSystem : EntitySystem
{
    [Dependency] private readonly StationRadioReceiverSystem _radio = default!;
    [Dependency] private readonly InstrumentSystem _instruments = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private TimeSpan _nextScan;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<StationRadioMixerComponent, StationRadioLiveMessage>(OnConnect);
        SubscribeLocalEvent<StationRadioInputComponent, InstrumentRadioBatch>(OnBatch);
        SubscribeLocalEvent<StationRadioInputComponent, ComponentShutdown>(OnRemoved);
    }

    private void OnConnect(Entity<StationRadioMixerComponent> mixer, ref StationRadioLiveMessage args)
    {
        var user = args.Actor;
        if (!_interaction.InRangeAndAccessible(user, mixer.Owner) ||
            mixer.Comp.RequiresPower && !_power.IsPowered(mixer.Owner) ||
            !_radio.TryGetLinkedPoweredServer(mixer.Owner, out var uid) ||
            !TryComp<StationRadioServerComponent>(uid, out var server))
            return;

        if (!args.Connect)
        {
            if (server.Live is { } live && TryGetEntity(live.Instrument, out var current))
                RemComp<StationRadioInputComponent>(current.Value);
            return;
        }

        if (server.Live != null)
            return;

        if (_hands.GetActiveItem(user) is { } held && TryComp<InstrumentComponent>(held, out var item))
        {
            TryConnect(mixer.Owner, (uid, server), user, (held, item), true);
            return;
        }

        // Stationary instruments are eligible only while this musician has their UI open.
        var query = EntityQueryEnumerator<InstrumentComponent, ActiveInstrumentComponent>();
        while (query.MoveNext(out var instrument, out var comp, out _))
        {
            if (comp.InstrumentPlayer == user && _transform.InRange(mixer.Owner, instrument, 3f) &&
                !_hands.IsHolding(user, instrument))
            {
                TryConnect(mixer.Owner, (uid, server), user, (instrument, comp), false);
                return;
            }
        }

        _popup.PopupEntity(Loc.GetString("pirate-radio-live-missing"), mixer.Owner, user);
    }

    private void TryConnect(EntityUid mixer, Entity<StationRadioServerComponent> server, EntityUid user,
        Entity<InstrumentComponent> instrument, bool handheld)
    {
        if (HasComp<StationRadioInputComponent>(instrument) ||
            instrument.Comp.InstrumentPlayer is { } other && other != user)
            return;

        var input = AddComp<StationRadioInputComponent>(instrument);
        input.Mixer = mixer;
        input.Server = server.Owner;
        input.Musician = user;
        input.Handheld = handheld;
        server.Comp.Live = _instruments.GetRadioTrack(instrument);
        _radio.SyncReceivers(server);
    }

    private bool Connected(EntityUid source, StationRadioInputComponent input)
    {
        return HasComp<ActorComponent>(input.Musician)
            && TryComp<InstrumentComponent>(source, out var instrument)
            && (input.Handheld ? _hands.IsHolding(input.Musician, source) : instrument.InstrumentPlayer == input.Musician)
            && TryComp<StationRadioMixerComponent>(input.Mixer, out var mixer)
            && (!mixer.RequiresPower || _power.IsPowered(input.Mixer))
            && _transform.InRange(input.Musician, input.Mixer, 3f)
            && _transform.InRange(source, input.Mixer, 3f)
            && _radio.TryGetLinkedPoweredServer(input.Mixer, out var uid) && uid == input.Server
            && TryComp<StationRadioServerComponent>(uid, out var server)
            && server.Live?.Instrument == GetNetEntity(source);
    }

    private void OnBatch(Entity<StationRadioInputComponent> ent, ref InstrumentRadioBatch args)
    {
        if (args.Musician != ent.Comp.Musician || !Connected(ent.Owner, ent.Comp))
            return;

        // Count events, not just packets. Disconnect instead of dropping individual note-offs.
        if (_timing.CurTime >= ent.Comp.ResetAt)
        {
            ent.Comp.Sent = 0;
            ent.Comp.ResetAt = _timing.CurTime + TimeSpan.FromSeconds(1);
        }

        if (!FitsBudget(ent.Comp.Sent, args.Count))
        {
            _popup.PopupEntity(Loc.GetString("pirate-radio-live-limit"), ent.Owner, args.Musician);
            RemComp<StationRadioInputComponent>(ent.Owner);
            return;
        }

        ent.Comp.Sent += args.Count;
        args.Accepted = !Comp<StationRadioServerComponent>(ent.Comp.Server).MusicMuted;
    }

    public static bool FitsBudget(int sent, int count) => count is > 0 and <= 60 && sent >= 0 && sent <= 240 - count;

    private void OnRemoved(Entity<StationRadioInputComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent.Comp.Server) ||
            !TryComp<StationRadioServerComponent>(ent.Comp.Server, out var server) ||
            server.Live?.Instrument != GetNetEntity(ent.Owner))
            return;

        server.Live = null;
        _radio.SyncReceivers((ent.Comp.Server, server));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_nextScan > _timing.CurTime)
            return;

        _nextScan = _timing.CurTime + TimeSpan.FromSeconds(0.25);
        var query = EntityQueryEnumerator<StationRadioInputComponent>();
        while (query.MoveNext(out var source, out var input))
        {
            if (!Connected(source, input))
                RemCompDeferred<StationRadioInputComponent>(source);
        }
    }
}
