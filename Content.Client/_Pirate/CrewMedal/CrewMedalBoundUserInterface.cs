// SPDX-FileCopyrightText: Impstation contributors
// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: AGPL-3.0-only AND MIT

using Content.Shared._Pirate.CrewMedal;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.CrewMedal;

public sealed class CrewMedalBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private CrewMedalWindow? _window;

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<CrewMedalWindow>();
        _window.OnReasonChanged += reason => SendMessage(new CrewMedalReasonChangedMessage(reason));
        if (State is CrewMedalState state)
            _window.UpdateState(state);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        if (state is CrewMedalState medal)
            _window?.UpdateState(medal);
    }
}
