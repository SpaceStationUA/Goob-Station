// SPDX-FileCopyrightText: 2026 MirageExe (Ratgore PR #228), Pirate contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared._Pirate.Poker;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.Poker;

public sealed class PokerTableBoundUserInterface(EntityUid owner, Enum key) : BoundUserInterface(owner, key)
{
    private PokerTableWindow? _window;

    protected override void Open()
    {
        if (IsOpened)
            return;

        base.Open();
        _window = this.CreateWindow<PokerTableWindow>();
        _window.OnAction += message => SendMessage(message);
        SendPredictedMessage(new PokerActionMessage(PokerAction.Request, 0));
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        if (message is PokerTableMessage state)
            _window?.UpdateState(state);
    }
}
