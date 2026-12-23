// SPDX-License-Identifier: AGPL-3.0-or-later

using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Administration;

/// <summary>
/// The server requests the stored ID with an empty GUID. The client replies once, using
/// an empty GUID on first use. Only the server assigns a new ID.
/// </summary>
public sealed class MsgPirateInstallation : NetMessage
{
    public Guid Id;

    public override MsgGroups MsgGroup => MsgGroups.Core;

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
        => Id = buffer.ReadGuid();

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
        => buffer.Write(Id);
}
