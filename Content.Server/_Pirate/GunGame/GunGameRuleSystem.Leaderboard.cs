// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.GunGame.Components;
using Content.Server.GameTicking;
using Content.Shared._Pirate.GunGame;
using Content.Shared.GameTicking;
using Robust.Shared.Player;

namespace Content.Server._Pirate.GunGame;

public sealed partial class GunGameRuleSystem
{
    private void StartLeaderboard(GunGameRuleComponent rule)
    {
        MatchToken.Register(() => RaiseNetworkEvent(new GunGameScoreClosedEvent()));
        SendLeaderboard(rule);
    }

    private void OnLeaderboardPlayerAttached(PlayerAttachedEvent args)
    {
        if (ActiveRule is { } active)
            SendLeaderboard(active.Comp, args.Player);
    }

    private void SendLeaderboard(GunGameRuleComponent rule, ICommonSession? recipient = null)
    {
        if (GameTicker.CurrentPreset?.ID != PresetId || GameTicker.RunLevel != GameRunLevel.InRound ||
            rule.Victor != null)
            return;

        var leaders = new List<GunGameLeader>(GunGameScoreEvent.MaxLeaders);
        var stageCount = rule.RewardSpawnsQueue.Count;
        foreach (var player in RankPlayers(rule))
        {
            if (!_player.TryGetPlayerData(player.UserId, out var data))
                continue;

            leaders.Add(new GunGameLeader(data.UserName, stageCount - player.RewardQueue.Count + 1));
            if (leaders.Count == GunGameScoreEvent.MaxLeaders)
                break;
        }

        var score = new GunGameScoreEvent(leaders.ToArray(), stageCount);
        if (recipient == null)
            RaiseNetworkEvent(score);
        else
            RaiseNetworkEvent(score, recipient);
    }

    private static IOrderedEnumerable<GunGamePlayerTrackingInfo> RankPlayers(GunGameRuleComponent rule)
    {
        return rule.PlayerInfo.Values.OrderBy(player => player.RewardQueue.Count).ThenByDescending(player => player.Kills);
    }
}
