// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

public enum PirateBitrunningTreatment : byte
{
    Damage,
    Wound,
    Refill,
}

[Serializable, NetSerializable]
public sealed partial class PirateBitrunningScenarioTreatmentEvent : DoAfterEvent
{
    [DataField]
    public PirateBitrunningTreatment Treatment;

    public override DoAfterEvent Clone() => new PirateBitrunningScenarioTreatmentEvent { Treatment = Treatment };
}
