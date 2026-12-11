// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Spy;
using Robust.Client.UserInterface;

namespace Content.Pirate.Client.Spy;

public sealed class SpyUplinkBoundUserInterface(EntityUid owner, Enum uiKey) : BoundUserInterface(owner, uiKey)
{
    private SpyUplinkMenu? _menu;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<SpyUplinkMenu>();
        _menu.OnCollect += (id, listing) => SendMessage(new SpyRewardSelectedMessage(id, listing));
        SendMessage(new SpyUplinkRequestMessage());
    }

    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is not SpyUplinkDataMessage data || _menu == null)
            return;

        _menu.UpdateBounties(data.Bounties);
        _menu.UpdateRefreshTime(data.NextRefresh);
        _menu.UpdateRewards(data.Rewards);
    }
}
