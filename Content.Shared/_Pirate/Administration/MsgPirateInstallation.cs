// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Database;
using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Administration;

/// <summary>
/// An empty ID requests a single report. Only the server assigns an installation ID.
/// Status and FirstAccountId are used solely in the client's reply.
/// </summary>
public sealed class MsgPirateInstallation : NetMessage
{
    public Guid Id;
    public bool AccountOnly;
    public FirstAccountStatus Status;
    public Guid FirstAccountId;

    public override MsgGroups MsgGroup => MsgGroups.Core;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Id = buffer.ReadGuid();
        Status = (FirstAccountStatus) buffer.ReadByte();
        FirstAccountId = buffer.ReadGuid();
        AccountOnly = buffer.ReadBoolean();
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Id);
        buffer.Write((byte) Status);
        buffer.Write(FirstAccountId);
        buffer.Write(AccountOnly);
    }
}
