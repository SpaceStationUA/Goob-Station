// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client._Pirate.ArenaConsole.UI;

[UsedImplicitly]
public sealed class ADTArenaTvBoundUserInterface : BoundUserInterface
{
    private ADTArenaTvWindow? _window;

    public ADTArenaTvBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();

        _window = this.CreateWindow<ADTArenaTvWindow>();
        _window.SetTv(Owner);
    }
}
