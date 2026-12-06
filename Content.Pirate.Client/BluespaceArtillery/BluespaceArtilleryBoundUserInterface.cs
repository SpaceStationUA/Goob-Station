// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Pirate.Shared.BluespaceArtillery;
using JetBrains.Annotations;
using Robust.Client.GameObjects;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.Pirate.Client.BluespaceArtillery;

[UsedImplicitly]
public sealed class BluespaceArtilleryBoundUserInterface : BoundUserInterface
{
    private BluespaceArtilleryWindow? _window;

    public BluespaceArtilleryBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<BluespaceArtilleryWindow>();
        _window.OnAssemble += () => SendMessage(new BsaAssembleMessage());
        _window.OnChangeOffset += (cannon, dx, dy, reset) => SendMessage(new BsaChangeOffsetMessage(cannon, dx, dy, reset));
        _window.OnFireBeacon += (cannon, target, mode) => SendMessage(new BsaFireBeaconMessage(cannon, target, mode));
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is BsaConsoleBoundUserInterfaceState s)
            _window?.UpdateState(s);
    }
}
