// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Audio.Jukebox;
using Content.Shared.Power;
using Robust.Server.GameObjects;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using JukeboxComponent = Content.Shared.Audio.Jukebox.JukeboxComponent;
using Robust.Shared.Random; // Pirate
using Content.Shared._Pirate.Audio.Jukebox; // Pirate: jukebox records

namespace Content.Server.Audio.Jukebox;


public sealed partial class JukeboxSystem : SharedJukeboxSystem
{
    [Dependency] private readonly IPrototypeManager _protoManager = default!;
    [Dependency] private readonly AppearanceSystem _appearanceSystem = default!;
    [Dependency] private readonly IRobustRandom _random = default!; // Pirate
    [Dependency] private readonly TransformSystem _transform = default!; // Pirate
    [Dependency] private readonly UserInterfaceSystem _userInterface = default!; // Pirate
    [Dependency] private readonly SharedJukeboxRecordSystem _records = default!; // Pirate: jukebox records

    public override void Initialize()
    {
        base.Initialize();
        // Pirate: queue requests and discard ejected records.
        Subs.BuiEvents<JukeboxComponent>(JukeboxUiKey.Key, subs =>
        {
            subs.Event<JukeboxQueueRequestMessage>(OnRequestQueue);
            subs.Event<JukeboxEnqueueMessage>(OnEnqueue);
            subs.Event<JukeboxEditQueueMessage>(OnEditQueue);
        });
        SubscribeLocalEvent<JukeboxComponent, Robust.Shared.Containers.EntRemovedFromContainerMessage>(OnQueuedRecordRemoved);
        SubscribeLocalEvent<JukeboxComponent, JukeboxSelectedMessage>(OnJukeboxSelected);
        SubscribeLocalEvent<JukeboxComponent, JukeboxPlayingMessage>(OnJukeboxPlay);
        SubscribeLocalEvent<JukeboxComponent, JukeboxPauseMessage>(OnJukeboxPause);
        SubscribeLocalEvent<JukeboxComponent, JukeboxStopMessage>(OnJukeboxStop);
        SubscribeLocalEvent<JukeboxComponent, JukeboxSetPlaybackModeMessage>(OnJukeboxSetPlayback); // Pirate
        SubscribeLocalEvent<JukeboxComponent, JukeboxSetTimeMessage>(OnJukeboxSetTime);
        SubscribeLocalEvent<JukeboxComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<JukeboxComponent, ComponentShutdown>(OnComponentShutdown);

        SubscribeLocalEvent<JukeboxComponent, ComponentStartup>(OnComponentStartup); // Pirate
        SubscribeLocalEvent<JukeboxComponent, PowerChangedEvent>(OnPowerChanged);
    }

    private void OnComponentInit(EntityUid uid, JukeboxComponent component, ComponentInit args)
    {
        if (HasComp<ApcPowerReceiverComponent>(uid))
        {
            TryUpdateVisualState(uid, component);
        }
    }

    // Pirate: Shuffle & Repeat
    private void OnComponentStartup(Entity<JukeboxComponent> entity, ref ComponentStartup ev)
    {
        UpdateUI(entity);
    }

    private void UpdateUI(Entity<JukeboxComponent> ent)
    {
        var state = new JukeboxInterfaceState(ent.Comp.PlaybackMode);
        _userInterface.SetUiState(ent.Owner, JukeboxUiKey.Key, state);
    }
    // End Pirate: Shuffle & Repeat

    private void OnJukeboxPlay(EntityUid uid, JukeboxComponent component, ref JukeboxPlayingMessage args)
    {
        if (Exists(component.AudioStream))
        {
            Audio.SetState(component.AudioStream, AudioState.Playing);
        }
        else
        {
            component.AudioStream = Audio.Stop(component.AudioStream);

            // Pirate: resume the queue if the selected record has been removed.
            if (component.SelectedSongId == null && component.SelectedRecord == null && PlayNext((uid, component)))
                return;

            // Pirate: Shuffling feature.
            if (component.PlaybackMode == JukeboxPlaybackMode.Shuffle
                && !component.FirstPlay)
            {
                #region Pirate: jukebox records - shuffle picks from inserted records as well
                var records = _records.GetRecords(uid);

                if (records.Count > 0 &&
                    _random.Prob(records.Count / (float) (records.Count + _protoManager.Count<JukeboxPrototype>())))
                {
                    component.SelectedSongId = null;
                    component.SelectedRecord = _random.Pick(records).Owner;
                }
                else if (_protoManager.TryGetRandom<JukeboxPrototype>(_random, out var newProto)
                         && newProto is JukeboxPrototype newJukeboxProto)
                {
                    component.SelectedSongId = newJukeboxProto;
                    component.SelectedRecord = null;
                }
                #endregion Pirate: jukebox records
            }
            // End Pirate

            // Pirate: jukebox records - a selected record wins over the prototype list.
            if (_records.TryPlayRecord((uid, component)))
                return;
            // End Pirate: jukebox records

            if (string.IsNullOrEmpty(component.SelectedSongId) ||
                !_protoManager.Resolve(component.SelectedSongId, out var jukeboxProto))
            {
                return;
            }

            component.AudioStream = Audio.PlayPvs(jukeboxProto.Path, uid, AudioParams.Default.WithMaxDistance(10f).WithVolume(-6f))?.Entity;

            // Pirate: shuffle state
            component.FirstPlay = false;
            // End Pirate

            Dirty(uid, component);
        }
    }

    private void OnJukeboxPause(Entity<JukeboxComponent> ent, ref JukeboxPauseMessage args)
    {
        Audio.SetState(ent.Comp.AudioStream, AudioState.Paused);
    }

    // Pirate: Shuffle & Repeat
    private void OnJukeboxSetPlayback(Entity<JukeboxComponent> ent, ref JukeboxSetPlaybackModeMessage playbackModeMessage)
    {
        if (ent.Comp.PlaybackMode != playbackModeMessage.PlaybackMode)
        {
            ent.Comp.PlaybackMode = playbackModeMessage.PlaybackMode;
            UpdateUI(ent);
            Dirty(ent);
        }
    }

    public AudioState GetAudioState(EntityUid? entity, AudioComponent? component = null)
    {
        if (entity == null || !Resolve(entity.Value, ref component, false))
            return AudioState.Stopped; // Consider no audio as stopped.

        return component.State;
    }
    // End Pirate: Shuffle & Repeat

    private void OnJukeboxSetTime(EntityUid uid, JukeboxComponent component, JukeboxSetTimeMessage args)
    {
        if (TryComp(args.Actor, out ActorComponent? actorComp))
        {
            var offset = actorComp.PlayerSession.Channel.Ping * 1.5f / 1000f;
            Audio.SetPlaybackPosition(component.AudioStream, args.SongTime + offset);
        }
    }

    private void OnPowerChanged(Entity<JukeboxComponent> entity, ref PowerChangedEvent args)
    {
        TryUpdateVisualState(entity);

        if (!this.IsPowered(entity.Owner, EntityManager))
        {
            Stop(entity);
        }
    }

    private void OnJukeboxStop(Entity<JukeboxComponent> entity, ref JukeboxStopMessage args)
    {
        Stop(entity);
    }

    // Pirate: Modified Stop() function for the Shuffling & Replay features.
    private void Stop(Entity<JukeboxComponent> entity)
    {
        //Audio.SetState(entity.Comp.AudioStream, AudioState.Stopped); // No longer needed since we're removing the AudioStream.
        entity.Comp.AudioStream = Audio.Stop(entity.Comp.AudioStream);
        entity.Comp.FirstPlay = true;
        Dirty(entity);
    }
    // End Pirate

    private void OnJukeboxSelected(EntityUid uid, JukeboxComponent component, JukeboxSelectedMessage args)
    {
        // Pirate: allow selecting songs while they're playing
        bool wasPlaying = Audio.IsPlaying(component.AudioStream);
        component.SelectedSongId = args.SongId;
        component.SelectedRecord = null; // Pirate: jukebox records
        DirectSetVisualState(uid, JukeboxVisualState.Select);
        component.Selecting = true;
        component.SelectAccumulator = 0;
        component.AudioStream = Audio.Stop(component.AudioStream);
        component.FirstPlay = true; // Prevent shuffling
        if (wasPlaying)
        {
            var msg = new JukeboxPlayingMessage();
            OnJukeboxPlay(uid, component, ref msg);
        }
        // End Pirate

        Dirty(uid, component);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<JukeboxComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.Selecting)
            {
                comp.SelectAccumulator += frameTime;
                if (comp.SelectAccumulator >= 0.5f)
                {
                    comp.SelectAccumulator = 0f;
                    comp.Selecting = false;

                    TryUpdateVisualState(uid, comp);
                }
            }

            // Pirate: naturally finished streams are deleted by the audio system.
            if (comp.AudioStream is not { } stream)
                continue;

            var finished = TerminatingOrDeleted(stream);
            if (finished)
            {
                comp.AudioStream = null;
                Dirty(uid, comp);
            }

            // Pirate: queued songs take precedence over shuffle and repeat.
            if ((comp.Queue.Count > 0 || comp.PlaybackMode != JukeboxPlaybackMode.Single) &&
                (finished || GetAudioState(stream) == AudioState.Stopped) &&
                !PlayNext((uid, comp)) && comp.PlaybackMode != JukeboxPlaybackMode.Single)
            {
                var msg = new JukeboxPlayingMessage();
                OnJukeboxPlay(uid, comp, ref msg);
            }
            // End Pirate
        }
    }

    private void OnComponentShutdown(EntityUid uid, JukeboxComponent component, ref ComponentShutdown args)
    {
        component.AudioStream = Audio.Stop(component.AudioStream);
    }

    private void DirectSetVisualState(EntityUid uid, JukeboxVisualState state)
    {
        _appearanceSystem.SetData(uid, JukeboxVisuals.VisualState, state);
    }

    private void TryUpdateVisualState(EntityUid uid, JukeboxComponent? jukeboxComponent = null)
    {
        if (!Resolve(uid, ref jukeboxComponent))
            return;

        var finalState = JukeboxVisualState.On;

        if (!this.IsPowered(uid, EntityManager))
        {
            finalState = JukeboxVisualState.Off;
        }

        _appearanceSystem.SetData(uid, JukeboxVisuals.VisualState, finalState);
    }
}
