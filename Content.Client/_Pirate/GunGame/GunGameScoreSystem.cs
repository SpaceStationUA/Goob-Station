// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.GunGame;
using Content.Shared.GameTicking;

namespace Content.Client._Pirate.GunGame;

public sealed class GunGameScoreSystem : EntitySystem
{
    public event Action<GunGameScoreEvent>? ScoreChanged;
    public event Action? ScoreClosed;

    public override void Initialize()
    {
        SubscribeNetworkEvent<GunGameScoreEvent>(score => ScoreChanged?.Invoke(score));
        SubscribeNetworkEvent<GunGameScoreClosedEvent>(_ => ScoreClosed?.Invoke());
        SubscribeNetworkEvent<RoundRestartCleanupEvent>(_ => ScoreClosed?.Invoke());
    }
}
