// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.MindLink;

[Serializable, NetSerializable]
public enum MindLinkUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class MindLinkTarget(NetEntity entity, string name, bool connected)
{
    public readonly NetEntity Entity = entity;
    public readonly string Name = name;
    public readonly bool Connected = connected;
}

[Serializable, NetSerializable]
public sealed class RequestMindLinkUiMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class MindLinkUiMessage(
    List<MindLinkTarget> targets,
    string? recipientName,
    bool isReply,
    bool canSendToAll)
    : BoundUserInterfaceMessage
{
    public readonly List<MindLinkTarget> Targets = targets;
    public readonly string? RecipientName = recipientName;
    public readonly bool IsReply = isReply;
    public readonly bool CanSendToAll = canSendToAll;
}

[Serializable, NetSerializable]
public sealed class SelectMindLinkTargetMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class SelectAllMindLinkTargetsMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class DisconnectMindLinkTargetMessage(NetEntity target) : BoundUserInterfaceMessage
{
    public readonly NetEntity Target = target;
}

[Serializable, NetSerializable]
public sealed class SendMindLinkMessage(string message) : BoundUserInterfaceMessage
{
    public const int MaxLength = 256;
    public readonly string Message = message;
}
