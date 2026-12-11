// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from https://github.com/impstation/imp-station-14/tree/95948b573ae926cfb5a98498100d8f0d3d704fb8

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Visitors;

[Serializable, NetSerializable]
public sealed partial class TouristCameraDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public enum TouristCameraVisuals : byte
{
    BaseLayer,
    LightLayer,
    Flashing,
}
