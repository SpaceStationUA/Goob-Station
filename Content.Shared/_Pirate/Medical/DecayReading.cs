// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Medical;

/// <summary>Estimated time remaining, or accumulated decay after the threshold.</summary>
[Serializable, NetSerializable]
public readonly record struct DecayReading(TimeSpan Time, bool Started, bool Paused);
