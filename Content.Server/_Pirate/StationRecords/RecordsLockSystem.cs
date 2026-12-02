// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking;

namespace Content.Server._Pirate.StationRecords;

public sealed class RecordsLockSystem : EntitySystem
{
    [Dependency] private readonly GameTicker _ticker = default!;

    public bool IsLocked()
    {
        return _ticker.IsGameRuleActive<RecordsLockedRuleComponent>();
    }
}
