using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Pirate.Shared.ShoeCovers.Events;

[Serializable, NetSerializable]
public sealed partial class WrappedShoesDoAfterEvent : SimpleDoAfterEvent;
