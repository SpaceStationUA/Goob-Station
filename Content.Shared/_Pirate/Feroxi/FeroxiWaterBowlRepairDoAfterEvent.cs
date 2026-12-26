using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Feroxi;

[Serializable, NetSerializable]
public sealed partial class FeroxiWaterBowlRepairDoAfterEvent : DoAfterEvent
{
    [DataField]
    public int CrackSerial;

    public FeroxiWaterBowlRepairDoAfterEvent()
    {
    }

    public FeroxiWaterBowlRepairDoAfterEvent(int crackSerial)
    {
        CrackSerial = crackSerial;
    }

    public override DoAfterEvent Clone() => this;
}
