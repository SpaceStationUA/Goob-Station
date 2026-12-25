// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Movement.Components;

/// <summary>
/// Reduces the gain of the wearer's normal footsteps on the server and the predicting client.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LightStepComponent : Component
{
    [DataField("volume"), AutoNetworkedField]
    public float Gain = 0.1f;
}
