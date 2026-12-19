// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking;
using Content.Server.Voting;
using Content.Shared.Database;
using Robust.Shared.Player;
using Content.Server.Voting.Managers;
using Content.Shared._Pirate.CCVars;
using Content.Server._Pirate.RoundEnd;
using Content.Shared.CCVar;
using Content.Shared.GameTicking.Components;

namespace Content.Server.RoundEnd;

public sealed partial class RoundEndSystem
{
    [Dependency] private readonly IVoteManager _vote = default!;

    private int _evacuationVoteId;
    private bool EvacuationVoteActive =>
        _vote.TryGetVote(_evacuationVoteId, out var vote) && !vote.Finished;

    private void CancelEvacuationVote()
    {
        if (_vote.TryGetVote(_evacuationVoteId, out var vote) && !vote.Finished)
            vote.Cancel();

        _evacuationVoteId = 0;
    }

    public void CallEvacuationVote()
    {
        if (EvacuationVoteActive)
            return;

        var options = new VoteOptions
        {
            Title = Loc.GetString("round-end-system-vote-title"),
            Duration = _cfg.GetCVar(PirateVars.EmergencyShuttleVoteTime),
            InitiatorText = Loc.GetString("vote-options-server-initiator-text"),
        };

        options.Options.Add((Loc.GetString("round-end-system-vote-end"), true));
        options.Options.Add((Loc.GetString("round-end-system-vote-continue"), false));

        var vote = _vote.CreateVote(options);
        _evacuationVoteId = vote.Id;

        vote.OnFinished += (_, args) =>
        {
            if (args.Winner == null || (bool)args.Winner)
                RequestRoundEnd(checkCooldown: false, text: "round-end-system-vote-shuttle-called-announcement");
        };
    }

    public string AdjustAutoCall(ICommonSession? admin, float seconds)
    {
        if (!float.IsFinite(seconds) || seconds == 0 || Math.Abs(seconds) > TimeSpan.FromDays(1).TotalSeconds)
            return Loc.GetString("pirate-admin-shift-invalid");

        var delay = GetShuttleVoteDelay();
        if (_gameTicker.RunLevel != GameRunLevel.InRound || delay <= TimeSpan.Zero ||
            _shuttle.EmergencyShuttleArrived || IsRoundEndRequested() || ExpectedCountdownEnd != null || EvacuationVoteActive)
            return Loc.GetString("pirate-admin-shift-unavailable");

        // Only the next vote or call moves. The existing reset restores the mode's normal delay.
        AutoCallStartTime += TimeSpan.FromSeconds(seconds);
        var remaining = AutoCallStartTime + delay - _gameTiming.CurTime;
        var message = Loc.GetString("pirate-admin-shift-changed",
            ("admin", admin?.Name ?? Loc.GetString("pirate-admin-console")),
            ("seconds", seconds),
            ("remaining", Math.Max(0, Math.Ceiling(remaining.TotalSeconds))));
        _adminLogger.Add(LogType.AdminCommands, LogImpact.High, $"{admin:actor} changed the next evacuation timer by {seconds} seconds.");
        _chatManager.SendAdminAnnouncement(message);
        return message;
    }

    private TimeSpan GetShuttleVoteDelay()
    {
        var query = EntityQueryEnumerator<ShuttleVoteRuleComponent, ActiveGameRuleComponent>();
        while (query.MoveNext(out var rule, out _))
        {
            var cvar = _autoCalledBefore ? rule.RepeatVoteCVar : rule.FirstVoteCVar;
            if (cvar != null && TryGetMinutesCVar(cvar, out var minutes))
                return TimeSpan.FromMinutes(minutes);

            var delay = _autoCalledBefore ? rule.RepeatVote : rule.FirstVote;
            if (delay != null)
                return delay.Value;
        }

        return TimeSpan.FromMinutes(_autoCalledBefore
            ? _cfg.GetCVar(CCVars.EmergencyShuttleAutoCallExtensionTime)
            : _cfg.GetCVar(CCVars.EmergencyShuttleAutoCallTime));
    }

    private readonly HashSet<string> _badShuttleVoteCVars = new();

    // Validate string CVar names before typed reads.
    private bool TryGetMinutesCVar(string name, out int minutes)
    {
        minutes = 0;
        if (!_cfg.IsCVarRegistered(name) || _cfg.GetCVarType(name) != typeof(int))
        {
            if (_badShuttleVoteCVars.Add(name))
                Log.Error($"Shuttle vote rule uses CVar '{name}', which is not a registered int CVar.");
            return false;
        }

        minutes = _cfg.GetCVar<int>(name);
        return true;
    }
}
