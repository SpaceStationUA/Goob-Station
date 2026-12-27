// SPDX-FileCopyrightText: 2025 _kote
// SPDX-License-Identifier: AGPL-3.0-only

using System.Numerics;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Posing;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PosingComponent : Component
{
    [AutoNetworkedField]
    public bool Posing;

    [AutoNetworkedField]
    public Vector2 CurrentOffset;

    [AutoNetworkedField]
    public Angle CurrentAngle;

    [DataField]
    public Vector2 OffsetLimits = new(0.3f, 0.3f);

    [DataField]
    public float AngleLimits = 180f;
}
