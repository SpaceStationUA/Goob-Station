// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.ZLevels.Audio;
using Content.Shared._Pirate.Audio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Power;
using Robust.Shared.Map;

namespace Content.Server._Pirate.StationRadio.Systems;

public sealed partial class StationRadioReceiverSystem
{
    [Dependency] private readonly CMUZLevelsAudioSystem _zAudio = default!;

    private readonly Dictionary<(EntityUid Source, EntityUid Map), EntityUid> _projections = new();
    private readonly Dictionary<(EntityUid Source, EntityUid Map), EntityCoordinates> _targets = new();
    private readonly List<EntityCoordinates> _sourceTargets = new();
    private float _nextProjectionScan;

    internal bool IsProjection(EntityUid uid) => HasComp<StationRadioReceiverAudioComponent>(uid);

    protected override void OnPowerChanged(Entity<StationRadioReceiverComponent> ent, ref PowerChangedEvent args)
        => _nextProjectionScan = 0f;

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_zAudio.CrossZAudioEnabled && _projections.Count == 0)
            return;

        // Recheck openings periodically, but propagate playback and mixer changes every tick.
        _nextProjectionScan -= frameTime;
        if (_nextProjectionScan <= 0f)
        {
            _nextProjectionScan = 0.5f;
            RefreshProjectionTargets();
        }

        foreach (var (key, uid) in _projections)
        {
            if (!_zAudio.CrossZAudioEnabled || !_targets.ContainsKey(key)
                || !TryComp<StationRadioReceiverComponent>(key.Source, out var source)
                || !CanProject(key.Source, source)
                || !TryComp<StationRadioReceiverComponent>(uid, out var copy))
            {
                _projections.Remove(key);
                TryQueueDel(uid);
                continue;
            }

            // SetTracks replaces the entire dictionary, including the original start times.
            if (copy.StudioStream == source.StudioStream && copy.Live == source.Live
                && copy.Tracks == source.Tracks && copy.Interference == source.Interference
                && copy.BoostVolume == source.BoostVolume && copy.Volume == source.Volume)
                continue;

            copy.Live = source.Live;
            copy.StudioStream = source.StudioStream;
            copy.Tracks = source.Tracks;
            copy.Interference = source.Interference;
            copy.BoostVolume = source.BoostVolume;
            copy.DefaultParams = source.DefaultParams;
            copy.BoostedParams = source.BoostedParams;
            copy.Volume = source.Volume;
            Dirty(uid, copy);
        }
    }

    private bool CanProject(EntityUid uid, StationRadioReceiverComponent receiver) =>
        receiver.PersonalListener == null
        && (receiver.StudioStream != 0 || receiver.Live != null || receiver.Tracks.Count > 0 || receiver.Interference > 0f)
        && receiver.Active && receiver.Volume > 0f && _power.IsPowered(uid);

    private void RefreshProjectionTargets()
    {
        _targets.Clear();
        var query = EntityQueryEnumerator<StationRadioReceiverComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var receiver, out var xform))
        {
            if (IsProjection(uid) || !CanProject(uid, receiver))
                continue;

            _zAudio.GetProjectionTargets(xform, _sourceTargets);
            foreach (var target in _sourceTargets)
                _targets[(uid, target.EntityId)] = target;
        }

        // Spawn outside the receiver query. Each copy has only the client playback state.
        foreach (var (key, target) in _targets)
        {
            if (_projections.TryGetValue(key, out var uid) && !TerminatingOrDeleted(uid))
            {
                if (Transform(uid).MapUid == key.Map)
                {
                    _transform.SetWorldPosition(uid, target.Position);
                    continue;
                }

                QueueDel(uid);
            }

            uid = SpawnAtPosition(null, target);
            AddComp<StationRadioReceiverAudioComponent>(uid);
            AddComp<StationRadioReceiverComponent>(uid);
            _projections[key] = uid;
        }
    }
}
