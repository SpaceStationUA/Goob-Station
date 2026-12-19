// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client._Funkystation.Radio;
using Content.Client._Pirate.Chat;
using Content.Client.UserInterface.Systems.Chat.Widgets;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Chat;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Chat;

// Pirate implementation of the RMC-14 #10277 and #9426 chat and announcement previews.
public sealed partial class ChatUIController
{
    [UISystemDependency] private readonly RadioChannelColorSystem? _radioColors = default;
    private ChatBox? _hudChat;
    private ChatHudPanel? _draftPanel;
    private ChatHudPanel? _announcementPanel;
    private bool _showDraft;
    private bool _showAnnouncements;
    private TimeSpan _announcementUntil;
    private Draft? _lastDraft;

    private void InitializeChatHud()
    {
        _config.OnValueChanged(PirateVars.ChatDraft, enabled => _showDraft = enabled, true);
        _config.OnValueChanged(PirateVars.AnnouncementHud, enabled => _showAnnouncements = enabled, true);
    }

    private void AttachChatHud(LayoutContainer viewport)
    {
        _announcementPanel = new ChatHudPanel { Visible = false };
        _draftPanel = new ChatHudPanel { Visible = false };
        _draftPanel.SetAnchor(new Vector2(0.5f, 0.58f));
        viewport.AddChild(_announcementPanel);
        viewport.AddChild(_draftPanel);
        LayoutContainer.SetAnchorPreset(_announcementPanel, LayoutContainer.LayoutPreset.Wide);
        LayoutContainer.SetAnchorPreset(_draftPanel, LayoutContainer.LayoutPreset.Wide);
    }

    private void DetachChatHud()
    {
        _announcementPanel?.Dispose();
        _announcementPanel = null;
        _draftPanel?.Dispose();
        _draftPanel = null;
        _lastDraft = null;
    }

    private void ShowAnnouncement(ChatMessage msg)
    {
        if (!_showAnnouncements || _announcementPanel == null ||
            _hudChat?.ChatInput.FilterButton.Popup.IsActive(msg.Channel) != true)
            return;

        _announcementPanel.SetAnchor(new Vector2(_config.GetCVar(PirateVars.AnnouncementHudX),
            _config.GetCVar(PirateVars.AnnouncementHudY)));
        _announcementPanel.ShowAnnouncement(
            FormattedMessage.RemoveMarkupPermissive(msg.WrappedMessage),
            _config.GetCVar(PirateVars.AnnouncementHudSize),
            Color.FromHex(_config.GetCVar(PirateVars.AnnouncementHudColor), Color.White));
        _announcementUntil = _timing.RealTime + TimeSpan.FromSeconds(10);
    }

    private void HideAnnouncement()
    {
        if (_announcementPanel != null)
            _announcementPanel.Visible = false;
    }

    private void UpdateChatHud()
    {
        if (_announcementPanel is { Visible: true } && (!_showAnnouncements || _timing.RealTime >= _announcementUntil))
            HideAnnouncement();

        if (_draftPanel == null || _hudChat == null)
            return;

        var chat = _hudChat.ChatInput;
        var input = chat.Input;
        if (!_showDraft || !input.HasKeyboardFocus() || input.Text.Length == 0)
        {
            if (_lastDraft != null)
            {
                _lastDraft = null;
                _draftPanel.Visible = false;
            }
            return;
        }

        // The selector has already resolved radio prefixes and special channels.
        // Cursor movement and selection changes do not raise OnTextChanged.
        var selector = chat.ChannelSelector;
        var current = new Draft(input.Text, selector.Text ?? string.Empty, selector.Modulate,
            input.CursorPosition, input.SelectionLower, input.SelectionUpper);
        if (_lastDraft == current)
            return;

        _lastDraft = current;
        _draftPanel.ShowDraft(current.Format());
    }

    internal readonly record struct Draft(string Text, string Channel, Color ChannelColor, int Cursor, int Lower, int Upper)
    {
        public FormattedMessage Format()
        {
            var result = new FormattedMessage();
            result.PushColor(ChannelColor);
            result.AddText($"[{Channel}] ");
            if (Lower == Upper)
            {
                result.AddText(Text[..Cursor]);
                result.AddText("│");
                result.AddText(Text[Cursor..]);
            }
            else
            {
                result.AddText(Text[..Lower]);
                result.PushColor(Color.White);
                result.AddText(Text[Lower..Upper]);
                result.Pop();
                result.AddText(Text[Upper..]);
            }

            result.Pop();
            return result;
        }
    }
}
