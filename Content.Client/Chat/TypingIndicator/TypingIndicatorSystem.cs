// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.CCVar;
using Content.Shared.Chat.TypingIndicator;
using Robust.Client.Player;
using Robust.Shared.Configuration;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client.Chat.TypingIndicator;

// Client-side typing system tracks user input in chat box
public sealed class TypingIndicatorSystem : SharedTypingIndicatorSystem
{
    [Dependency] private readonly IGameTiming _time = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;

    private readonly TimeSpan _typingTimeout = TimeSpan.FromSeconds(2);
    private TimeSpan _lastTextChange;
    private bool _isClientTyping;
    private bool _isClientChatFocused;

    public override void Initialize()
    {
        base.Initialize();

        Subs.CVar(_cfg, CCVars.ChatShowTypingIndicator, OnShowTypingChanged);
    }

    public void ClientChangedChatText()
    {
        // don't update it if player don't want to show typing indicator
        if (!_cfg.GetCVar(CCVars.ChatShowTypingIndicator))
            return;

        // client typed something - show typing indicator
        _isClientTyping = true;
        ClientUpdateTyping();
        _lastTextChange = _time.CurTime;
    }

    // Pirate: interfaces can show a purpose-specific typing indicator.
    public void ClientAlternateTyping(ProtoId<TypingIndicatorPrototype> prototype)
    {
        if (!_cfg.GetCVar(CCVars.ChatShowTypingIndicator))
            return;

        _isClientTyping = true;
        _lastTextChange = _time.CurTime;
        ClientUpdateTyping(prototype);
    }

    public void ClientSubmittedChatText()
    {
        // don't update it if player don't want to show typing
        if (!_cfg.GetCVar(CCVars.ChatShowTypingIndicator))
            return;

        // client submitted text - hide typing indicator
        _isClientTyping = false;
        ClientUpdateTyping();
    }

    public void ClientChangedChatFocus(bool isFocused)
    {
        // don't update it if player don't want to show typing
        if (!_cfg.GetCVar(CCVars.ChatShowTypingIndicator))
            return;

        // client submitted text - hide typing indicator
        _isClientChatFocused = isFocused;
        ClientUpdateTyping();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_time.IsFirstTimePredicted)
            return;

        // check if client didn't changed chat text box for a long time
        if (_isClientTyping)
        {
            var dif = _time.CurTime - _lastTextChange;
            if (dif > _typingTimeout)
            {
                // client didn't typed anything for a long time - change indicator
                _isClientTyping = false;
                ClientUpdateTyping();
            }
        }
    }

    private void ClientUpdateTyping(ProtoId<TypingIndicatorPrototype>? prototype = null)
    {
        // Pirate: chat and AAC can stay open while the player detaches.
        if (_playerManager.LocalEntity is not { } uid || TerminatingOrDeleted(uid))
            return;

        var state = TypingIndicatorState.None;
        if (prototype != null || _isClientChatFocused)
            state = _isClientTyping ? TypingIndicatorState.Typing : TypingIndicatorState.Idle;

        // Pirate: without prediction the visible state may predate the last submit.
        if (state == TypingIndicatorState.Typing &&
            _cfg.GetCVar(Robust.Shared.CVars.NetPredict) &&
            IsTypingWith(uid, prototype))
            return;

        RaisePredictiveEvent(new TypingChangedEvent(state, prototype));
    }

    private void OnShowTypingChanged(bool showTyping)
    {
        // hide typing indicator immediately if player don't want to show it anymore
        if (!showTyping)
        {
            _isClientTyping = false;
            ClientUpdateTyping();
        }
    }
}
