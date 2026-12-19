// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Audio.Jukebox;

// Frontier #4259, extended to handle physical records. The UI sends IDs, never a path.
[Serializable, NetSerializable]
public readonly record struct JukeboxTrack(string? SongId, NetEntity? Record);

[Serializable, NetSerializable]
public sealed class JukeboxQueueRequestMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class JukeboxQueueMessage(JukeboxTrack[] tracks) : BoundUserInterfaceMessage
{
    public JukeboxTrack[] Tracks { get; } = tracks;
}

[Serializable, NetSerializable]
public sealed class JukeboxEnqueueMessage(JukeboxTrack track) : BoundUserInterfaceMessage
{
    public JukeboxTrack Track { get; } = track;
}

[Serializable, NetSerializable]
public sealed class JukeboxEditQueueMessage(int index, JukeboxTrack track, int offset) : BoundUserInterfaceMessage
{
    public int Index { get; } = index;
    public JukeboxTrack Track { get; } = track;
    public int Offset { get; } = offset;
}

public sealed class JukeboxQueue
{
    public const int Limit = 20;
    private readonly List<JukeboxTrack> _tracks = new();
    public int Count => _tracks.Count;

    public JukeboxTrack[] Snapshot() => _tracks.ToArray();

    public bool Add(JukeboxTrack track)
    {
        if (Count >= Limit || (track.Record == null) == string.IsNullOrEmpty(track.SongId))
            return false;

        _tracks.Add(track);
        return true;
    }

    public bool RemoveRecord(NetEntity record)
        => _tracks.RemoveAll(entry => entry.Record == record) > 0;

    // Another player may have changed the queue since this window was updated.
    public bool Edit(int index, JukeboxTrack expected, int offset)
    {
        if (index < 0 || index >= Count || _tracks[index] != expected || offset is < -1 or > 1)
            return false;

        if (offset == 0)
        {
            _tracks.RemoveAt(index);
            return true;
        }

        var other = index + offset;
        if (other < 0 || other >= Count)
            return false;

        (_tracks[index], _tracks[other]) = (_tracks[other], _tracks[index]);
        return true;
    }

    public bool TryTake(out JukeboxTrack track)
    {
        track = default;
        if (Count == 0)
            return false;

        track = _tracks[0];
        _tracks.RemoveAt(0);
        return true;
    }
}
