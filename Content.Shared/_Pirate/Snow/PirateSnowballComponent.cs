// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Snow;

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateSnowballComponent : Component
{
    // Server-only state; clients do not use this flag.
    [DataField]
    public bool ReturnToThrower;
}
