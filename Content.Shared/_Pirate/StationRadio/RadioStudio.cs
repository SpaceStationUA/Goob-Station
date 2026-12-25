// SPDX-License-Identifier: AGPL-3.0-or-later

using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.StationRadio;

[Serializable, NetSerializable]
public sealed class RadioStudioRequest : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class RadioStudioLink(string url, int statusPort, string ticket) : BoundUserInterfaceMessage
{
    public readonly string Url = url;
    public readonly int StatusPort = statusPort;
    public readonly string Ticket = ticket;
}

/// <summary>One independently decodable 20 ms mono ADPCM packet per listener.</summary>
public sealed class MsgRadioStudioFrame : NetMessage
{
    public const int SampleRate = 32000;
    public const int Samples = SampleRate / 50;
    public const int EncodedBytes = 3 + Samples / 2;

    public override MsgGroups MsgGroup => MsgGroups.Core;
    public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.Unreliable;

    public uint Stream;
    public ushort Sequence;
    public byte[] Payload = [];

    public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
    {
        Stream = buffer.ReadUInt32();
        Sequence = buffer.ReadUInt16();
        Payload = buffer.ReadBytes(EncodedBytes);
    }

    public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
    {
        buffer.Write(Stream);
        buffer.Write(Sequence);
        buffer.Write(Payload);
    }
}
