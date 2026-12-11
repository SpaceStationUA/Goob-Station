// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem
{
    private void SellPirateGoods(EntityUid console, EntityUid grid)
    {
        GetPalletGoods(grid, out var toSell, out var goods);
        var payout = (int) goods.Sum(good => good.Item3);
        if (payout <= 0)
            return;

        // A pirate sale must not complete station bounties or credit a department.
        foreach (var item in toSell)
            Del(item);

        _stack.SpawnAtPosition(payout, "Credit", Transform(console).Coordinates);
        _audio.PlayPvs(ApproveSound, console);
        UpdatePalletConsoleInterface(console);
    }
}
