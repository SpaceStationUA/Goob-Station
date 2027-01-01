// SPDX-FileCopyrightText: 2026 SpaceStationUA
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared._Pirate.Chat;
using Content.Shared.Chat;

namespace Content.Client.UserInterface.Systems.Chat;

public sealed partial class ChatUIController
{
    // The selector reads ChannelPrefixes during UI startup, before Initialize().
    static ChatUIController()
    {
        RegisterStaffChatPrefixes();
    }

    private static void RegisterStaffChatPrefixes()
    {
        foreach (var chat in StaffChats.All)
        {
            PrefixToChannel[chat.Prefix] = chat.SelectChannel;
            ChannelPrefixes[chat.SelectChannel] = chat.Prefix;
        }
    }

    private static bool IsPrivateChannel(ChatSelectChannel channel)
    {
        return channel == ChatSelectChannel.Mentor || StaffChats.TryGet(channel, out _);
    }

    // A private draft must not end up in another channel if a ticket closes or permissions change.
    private bool CanSubmitPrivateMessage(ChatBox box, ChatSelectChannel channel)
    {
        if (!IsPrivateChannel(channel))
            return true;

        var input = box.ChatInput.Input;
        if (input.History.Count > 0 && input.History[^1] == input.Text)
        {
            input.History.RemoveAt(input.History.Count - 1);
            input.HistoryIndex = input.History.Count;
        }

        if ((CanSendChannels & channel) != 0)
            return true;

        box.AddLine(Loc.GetString("pirate-chat-private-unavailable"), Color.Orange);
        return false;
    }

    private void UpdateStaffChatPermissions()
    {
        var data = _admin.GetAdminData();
        foreach (var chat in StaffChats.All)
        {
            if (!StaffChats.CanUse(data, chat))
                continue;

            FilterableChannels |= chat.Channel;
            CanSendChannels |= chat.SelectChannel;
        }
    }
}
