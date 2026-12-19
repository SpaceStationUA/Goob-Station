// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.Audio.Jukebox; // Pirate
using Robust.Shared.Audio.Systems;
using Robust.Shared.Serialization; // Pirate

namespace Content.Shared.Audio.Jukebox;

public abstract class SharedJukeboxSystem : EntitySystem
{
    [Dependency] protected readonly SharedAudioSystem Audio = default!;
}

// Pirate: Shuffle & Repeat
[Serializable, NetSerializable]
public sealed class JukeboxInterfaceState(JukeboxPlaybackMode playbackMode, JukeboxTrack[] queue) : BoundUserInterfaceState
{
    public JukeboxTrack[] Queue { get; } = queue;
    public JukeboxPlaybackMode PlaybackMode { get; set; } = playbackMode;
}
// End Pirate: Shuffle & Repeat
