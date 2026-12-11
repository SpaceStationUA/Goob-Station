// SPDX-License-Identifier: MIT
// Adapted from Starlight (see LICENSE-Starlight.txt).

using Content.Shared._Pirate.Cargo.MailCompanion;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.Cargo.MailCompanion;

[UsedImplicitly]
public sealed class MailCompanionBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private MailCompanionWindow? _window;

    protected override void Open()
    {
        base.Open();

        EntityUid? gridUid = null;

        if (EntMan.TryGetComponent<TransformComponent>(Owner, out var xform))
            gridUid = xform.GridUid;
        _window = this.CreateWindow<MailCompanionWindow>();
        _window.Set(gridUid, Owner);
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is MailCompanionState companionState)
            _window?.UpdateState(companionState, Owner);
    }
}
