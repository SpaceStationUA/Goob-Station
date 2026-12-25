// SPDX-License-Identifier: AGPL-3.0-only
// Ported from Impstation #3377.

using Content.Shared._Pirate.Service;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.Service;

[UsedImplicitly]
public sealed class ServiceJobBoardBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    [ViewVariables]
    private ServiceJobBoardMenu? _menu;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<ServiceJobBoardMenu>();

        _menu.OnSelectButtonPressed += (id, revision) =>
            SendMessage(new ServiceJobBoardSelectMessage(id, revision));
    }

    protected override void UpdateState(BoundUserInterfaceState message)
    {
        base.UpdateState(message);

        if (message is not ServiceJobBoardConsoleState state)
            return;

        _menu?.Update(state);
    }
}
