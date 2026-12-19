// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chat;
using Robust.Shared.Input;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Chat.Widgets;

// Inspired by AdventureTimeSS14/space_station_ADT's chat search. Keep the live log intact
// so searching never replays sounds, marks messages read or changes the scroll position.
public partial class ChatBox
{
    private const int SearchLimit = 1000;
    private const int SearchBatch = 96;
    private string _query = string.Empty;
    private int _nextSearchIndex;
    private TimeSpan _searchAfter;

    private void InitializeSearch()
    {
        ChatInput.SearchButton.OnToggled += args => ToggleSearch(args.Pressed);
        CloseSearchButton.OnPressed += _ => ToggleSearch(false);
        SearchInput.OnKeyBindDown += args =>
        {
            if (args.Function != EngineKeyFunctions.TextReleaseFocus)
                return;

            ToggleSearch(false);
            args.Handle();
        };
        SearchInput.OnTextChanged += args =>
        {
            _query = args.Text.Trim();
            ResetSearch();
            _searchAfter = _timing.RealTime + TimeSpan.FromMilliseconds(150);
        };
        _controller.FilterableChannelsChanged += SearchPermissionsChanged;
    }

    private void ToggleSearch(bool open)
    {
        SearchRow.Visible = ChatInput.SearchButton.Pressed = open;
        if (open)
        {
            SearchInput.GrabKeyboardFocus();
            return;
        }

        SearchInput.ReleaseKeyboardFocus();
        SearchInput.Clear();
        _query = string.Empty;
        ResetSearch();
    }

    private void SearchPermissionsChanged(ChatChannel channels) => ResetSearch();

    private void ResetSearch()
    {
        if (!SearchResults.Visible && _query.Length == 0)
            return;

        _nextSearchIndex = -1;
        SearchResults.Clear();
        SearchResults.ScrollToBottom();
        SearchResults.Visible = _query.Length > 0;
        Contents.Visible = !SearchResults.Visible;
        SearchCount.Text = SearchResults.Visible ? "…" : string.Empty;
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        if (!SearchResults.Visible || _timing.RealTime < _searchAfter)
            return;

        var history = _controller.History;
        if (_nextSearchIndex == history.Count)
            return;

        // Scan in small batches. Once caught up, only newly arrived entries are inspected.
        _nextSearchIndex = Math.Max(_nextSearchIndex, 0);
        var end = Math.Min(history.Count, _nextSearchIndex + SearchBatch);
        var channels = _controller.FilterableChannels & ChatInput.FilterButton.Popup.GetActive();
        while (_nextSearchIndex < end)
        {
            var (tick, msg) = history[_nextSearchIndex++];
            if (!MatchesSearch(tick, _createdTick, msg, channels, _query))
                continue;

            var line = FormatLine(msg.WrappedMessage, msg.MessageColorOverride ?? msg.Channel.TextColor());
            SearchResults.AddMessage(line, tagsAllowed: null);
            if (SearchResults.EntryCount > SearchLimit)
                SearchResults.RemoveEntry(0);
        }

        if (_nextSearchIndex == history.Count)
            SearchCount.Text = SearchResults.EntryCount == SearchLimit
                ? Loc.GetString("pirate-chat-search-limit", ("limit", SearchLimit))
                : Loc.GetString("pirate-chat-search-count", ("count", SearchResults.EntryCount));
    }

    internal static bool MatchesSearch(GameTick tick, GameTick created, ChatMessage msg, ChatChannel channels, string query)
    {
        if (tick < created || msg.HideChat || (channels & msg.Channel) == 0)
            return false;

        // Use visible text only. The raw payload can include text omitted from the displayed line.
        var text = FormattedMessage.RemoveMarkupPermissive(msg.WrappedMessage);
        return text.Contains(query, StringComparison.OrdinalIgnoreCase);
    }
}
