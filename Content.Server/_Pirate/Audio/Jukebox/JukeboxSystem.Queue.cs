// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Audio.Jukebox;
using Content.Shared.Audio.Jukebox;
using Robust.Shared.Containers;

namespace Content.Server.Audio.Jukebox;

public sealed partial class JukeboxSystem
{
    // Keep the queue out of UserInterfaceComponent.States, which is replicated to everyone in PVS.
    private void OnRequestQueue(Entity<JukeboxComponent> ent, ref JukeboxQueueRequestMessage args)
    {
        if (ent.Comp.Queue.Count > 0)
            _userInterface.ServerSendUiMessage(ent.Owner, JukeboxUiKey.Key,
                new JukeboxQueueMessage(ent.Comp.Queue.Snapshot()), args.Actor);
    }

    private void SendQueue(Entity<JukeboxComponent> ent)
    {
        if (_userInterface.IsUiOpen(ent.Owner, JukeboxUiKey.Key))
            _userInterface.ServerSendUiMessage(ent.Owner, JukeboxUiKey.Key,
                new JukeboxQueueMessage(ent.Comp.Queue.Snapshot()));
    }

    private void OnEnqueue(Entity<JukeboxComponent> ent, ref JukeboxEnqueueMessage args)
    {
        if (ent.Comp.Queue.Count >= JukeboxQueue.Limit ||
            !IsPlayable(ent.Owner, args.Track) || !ent.Comp.Queue.Add(args.Track))
            return;

        // Start an idle machine, but never interrupt the current song (including a pause).
        if (ent.Comp.AudioStream == null)
            PlayNext(ent);
        else
            SendQueue(ent);
    }

    private bool IsPlayable(EntityUid uid, JukeboxTrack track)
    {
        if (track.Record is not { } netRecord)
            return !string.IsNullOrEmpty(track.SongId) && _protoManager.HasIndex<JukeboxPrototype>(track.SongId);

        return track.SongId == null &&
               TryComp<JukeboxRecordsComponent>(uid, out var records) &&
               TryGetEntity(netRecord, out var record) &&
               records.Container.Contains(record.Value) &&
               TryComp<JukeboxRecordComponent>(record, out var component) &&
               _records.IsTrackAvailable((record.Value, component));
    }

    private void OnEditQueue(Entity<JukeboxComponent> ent, ref JukeboxEditQueueMessage args)
    {
        if (ent.Comp.Queue.Edit(args.Index, args.Track, args.Offset))
            SendQueue(ent);
    }

    private void OnQueuedRecordRemoved(Entity<JukeboxComponent> ent, ref EntRemovedFromContainerMessage args)
    {
        if (ent.Comp.Queue.Count > 0 && ent.Comp.Queue.RemoveRecord(GetNetEntity(args.Entity)))
            SendQueue(ent);
    }

    private bool PlayNext(Entity<JukeboxComponent> ent)
    {
        if (ent.Comp.Queue.Count == 0)
            return false;

        while (ent.Comp.Queue.TryTake(out var track))
        {
            if (!IsPlayable(ent.Owner, track))
                continue;

            var comp = ent.Comp;
            comp.AudioStream = Audio.Stop(comp.AudioStream);
            comp.SelectedSongId = track.SongId;
            comp.SelectedRecord = track.Record is { } record ? GetEntity(record) : null;
            comp.FirstPlay = true;
            SendQueue(ent);
            var play = new JukeboxPlayingMessage();
            OnJukeboxPlay(ent.Owner, comp, ref play);
            return true;
        }

        SendQueue(ent);
        return false;
    }
}
