// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Away;

// A connected player's short absence must never set SSD, release a job or authorize cryo.
[RegisterComponent, NetworkedComponent]
public sealed partial class AwayComponent : Component
{
    public TimeSpan Until;
}

[Serializable, NetSerializable]
public sealed partial class GoAwayDoAfterEvent : DoAfterEvent
{
    public int Minutes;
    [NonSerialized] public NetUserId Player;

    public override DoAfterEvent Clone() => new GoAwayDoAfterEvent { Minutes = Minutes, Player = Player };
}
