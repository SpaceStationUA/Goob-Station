// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared.Shuttles.Events;

[Serializable, NetSerializable]
public sealed class IFFApplyRadarSettingsMessage : BoundUserInterfaceMessage
{
    public const int MaxCallsignLength = 32;
    public Color Color;
    public string? Name;
}
