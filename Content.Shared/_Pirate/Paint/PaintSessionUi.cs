// SPDX-License-Identifier: AGPL-3.0-only
// Pirate: ADT's drawing sessions adapted to the in-round paint canvas.

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Paint;

[Serializable, NetSerializable]
public enum PaintSessionAction : byte
{
    Start,
    Invite,
    Request,
    Cancel,
    Accept,
    Decline,
    Remove,
    Leave,
    Transfer,
    Create,
    Select,
    Rename,
    Raise,
    Lower,
    Opacity,
    Toggle,
    Delete,
}

[Serializable, NetSerializable]
public enum PaintRequest : byte
{
    None,
    Invited,
    Requested,
}

[Serializable, NetSerializable]
public sealed class PaintSessionMessage(
    PaintSessionAction action,
    NetEntity target = default,
    int layer = 0,
    string name = "",
    byte opacity = 100) : BoundUserInterfaceMessage
{
    public readonly PaintSessionAction Action = action;
    public readonly NetEntity Target = target;
    public readonly int Layer = layer;
    public readonly string Name = name;
    public readonly byte Opacity = opacity;
}

[Serializable, NetSerializable]
public sealed record PaintParticipant(
    NetEntity User,
    string Name,
    bool Present,
    bool Editor,
    PaintRequest Request,
    bool CanRequest,
    int Selected);

[Serializable, NetSerializable]
public sealed record PaintLayerInfo(
    int Id,
    NetEntity Owner,
    string Artist,
    string Name,
    bool Visible,
    byte Opacity);

[Serializable, NetSerializable]
public sealed class PaintSessionState : BoundUserInterfaceState
{
    public const int MaxEditors = 4;
    public const int MaxLayersPerMember = 8;
    public const int MaxLayers = 32;
    public const int MaxNameLength = 32;

    public NetEntity Host;
    public PaintParticipant[] Members = [];
    public PaintLayerInfo[] Layers = [];
}
