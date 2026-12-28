// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;

namespace Content.Shared._Pirate.Bathroom;

/// <summary>
/// Lets mobs with <see cref="BathroomNeedsComponent"/> relieve themselves here.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState, AutoGenerateComponentPause]
[Access(typeof(SharedBathroomNeedsSystem))]
public sealed partial class ToiletWasteComponent : Component
{
    /// <summary>
    /// Used and not flushed yet.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Unflushed;

    /// <summary>
    /// How many portions of fertilizer can be taken out.
    /// </summary>
    [DataField]
    public int Dung;

    [DataField]
    public int MaxDung = 3;

    /// <summary>
    /// Can be neither used nor flushed until somebody uses a plunger.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Clogged;

    [DataField]
    public float ClogChance = 0.2f;

    /// <summary>
    /// How long it can stay unflushed before it starts to smell.
    /// </summary>
    [DataField]
    public TimeSpan SmellDelay = TimeSpan.FromSeconds(60);

    [DataField]
    public TimeSpan SmellInterval = TimeSpan.FromSeconds(5);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextSmell;

    [DataField]
    public float SmellRange = 2.5f;

    /// <summary>
    /// Disgust added every <see cref="SmellInterval"/>. Mobs lose 2 per second on their own.
    /// </summary>
    [DataField]
    public float SmellDisgust = 14f;

    [DataField]
    public SoundSpecifier FlushSound = new SoundPathSpecifier("/Audio/Effects/Fluids/flush.ogg");

    [DataField]
    public SoundSpecifier UnclogSound = new SoundPathSpecifier("/Audio/Effects/Fluids/glug.ogg");
}

[Serializable, NetSerializable]
public enum BathroomNeed : byte
{
    Bladder,
    Bowel,
}

[Serializable, NetSerializable]
public sealed partial class RelieveDoAfterEvent : SimpleDoAfterEvent
{
    public BathroomNeed Need;

    public RelieveDoAfterEvent(BathroomNeed need)
    {
        Need = need;
    }
}

[Serializable, NetSerializable]
public sealed partial class UrineSampleDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class UnclogToiletDoAfterEvent : SimpleDoAfterEvent;
