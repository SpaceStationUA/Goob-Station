// SPDX-License-Identifier: AGPL-3.0-or-later

using Lidgren.Network;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared.Voting
{
    public sealed partial class MsgVoteData : NetMessage // Pirate: voting penalties and runoffs
    {
        public override MsgGroups MsgGroup => MsgGroups.Command;

        public int VoteId;
        public bool VoteActive;
        public string VoteTitle = string.Empty;
        public string VoteInitiator = string.Empty;
        public TimeSpan StartTime; // Server RealTime.
        public TimeSpan EndTime; // Server RealTime.
        // Pirate - map vote previews
        public (ushort votes, string name, string? icon, EntProtoId? preview, string? hint)[] Options = default!;
        public bool IsYourVoteDirty;
        public byte? YourVote;
        public bool DisplayVotes;
        public int TargetEntity;

        public override void ReadFromBuffer(NetIncomingMessage buffer, IRobustSerializer serializer)
        {
            VoteId = buffer.ReadVariableInt32();
            VoteActive = buffer.ReadBoolean();
            buffer.ReadPadBits();

            if (!VoteActive)
                return;

            VoteTitle = buffer.ReadString();
            VoteInitiator = buffer.ReadString();
            StartTime = TimeSpan.FromTicks(buffer.ReadInt64());
            EndTime = TimeSpan.FromTicks(buffer.ReadInt64());
            DisplayVotes = buffer.ReadBoolean();
            TargetEntity = buffer.ReadVariableInt32();

            var length = buffer.ReadByte();
            buffer.AssertAtLeastSize(length * (sizeof(short) + NetMessageExt.MinSizeOfString)); // Pirate: Omu #2166, retain map vote previews.
            Options = new (ushort votes, string name, string? icon, EntProtoId? preview, string? hint)[length];
            for (var i = 0; i < Options.Length; i++)
            {
                var votes = buffer.ReadUInt16();
                var name = buffer.ReadString();
                var icon = buffer.ReadBoolean() ? buffer.ReadString() : null;
                EntProtoId? preview = buffer.ReadBoolean()
                    ? new EntProtoId(buffer.ReadString())
                    : default;
                var hint = buffer.ReadBoolean() ? buffer.ReadString() : null; // Pirate
                Options[i] = (votes, name, icon, preview, hint);
            }

            ReadPirateSubtractions(buffer); // Pirate: voting penalties and runoffs
            IsYourVoteDirty = buffer.ReadBoolean();
            if (IsYourVoteDirty)
            {
                YourVote = buffer.ReadBoolean() ? buffer.ReadByte() : null;
            }
        }

        public override void WriteToBuffer(NetOutgoingMessage buffer, IRobustSerializer serializer)
        {
            buffer.WriteVariableInt32(VoteId);
            buffer.Write(VoteActive);
            buffer.WritePadBits();

            if (!VoteActive)
                return;

            buffer.Write(VoteTitle);
            buffer.Write(VoteInitiator);
            buffer.Write(StartTime.Ticks);
            buffer.Write(EndTime.Ticks);
            buffer.Write(DisplayVotes);
            buffer.WriteVariableInt32(TargetEntity);

            buffer.Write((byte) Options.Length);
            foreach (var (votes, name, icon, preview, hint) in Options)
            {
                buffer.Write(votes);
                buffer.Write(name);
                buffer.Write(icon is not null);
                if (icon is not null)
                    buffer.Write(icon);

                buffer.Write(preview is not null);
                if (preview is { } previewId)
                    buffer.Write(previewId.Id);

                // Pirate: only arena ballots carry mode details.
                buffer.Write(hint != null);
                if (hint != null)
                    buffer.Write(hint);
            }

            WritePirateSubtractions(buffer); // Pirate: voting penalties and runoffs
            buffer.Write(IsYourVoteDirty);
            if (IsYourVoteDirty)
            {
                buffer.Write(YourVote.HasValue);
                if (YourVote.HasValue)
                {
                    buffer.Write(YourVote.Value);
                }
            }
        }

        public override NetDeliveryMethod DeliveryMethod => NetDeliveryMethod.ReliableOrdered;
    }
}
