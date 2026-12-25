// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Medical;

[Serializable, NetSerializable]
public readonly record struct RobotReading(int? ChargePercent, bool PanelLocked, bool CanRestart);

[Serializable, NetSerializable]
public readonly record struct BorgBeacon(int X, int Y, int? Deck, bool InactiveBrain);
