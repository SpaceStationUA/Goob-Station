// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2432 (Natch and fish).

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.ArmWrestling;

[Serializable, NetSerializable]
public sealed class ArmWrestlingLeaveEvent : EntityEventArgs;
