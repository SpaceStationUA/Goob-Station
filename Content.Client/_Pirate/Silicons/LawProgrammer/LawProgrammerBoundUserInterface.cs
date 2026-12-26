// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.Silicons.LawProgrammer;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.Silicons.LawProgrammer;

public sealed class LawProgrammerBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private LawProgrammerWindow? _window;

    public LawProgrammerBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey) {}

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<LawProgrammerWindow>();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not LawProgrammerBuiState casted)
            return;

        _window?.Update(casted);
    }
}
