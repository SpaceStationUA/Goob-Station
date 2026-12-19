// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Client.RoundEnd;
using Content.Shared.GameTicking;
using Robust.Client.UserInterface;
using Robust.Shared.Console;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Replay;

public sealed partial class ReplayObserverSystem
{
    [Dependency] private readonly IConsoleHost _conHost = default!;
    [Dependency] private readonly IUserInterfaceManager _uiManager = default!;

    private const string RoundSummaryCommand = "replay_round_summary";

    // The summary is sent a few minutes before the recording ends; this bounds how far back we load.
    private static readonly TimeSpan RoundEndSearchWindow = TimeSpan.FromMinutes(20);

    private static readonly TimeSpan SummaryFrameBudget = TimeSpan.FromMilliseconds(2);

    private int? _summaryIndex;
    private TimeSpan _summaryCutoff;
    private IConsoleShell? _summaryShell;
    private bool _roundEndSearched;
    private RoundEndMessageEvent? _roundEnd;

    private void InitializeRoundSummary()
    {
        _replayPlayback.ReplayPlaybackStarted += OnRoundSummaryPlaybackStarted;
        _replayPlayback.ReplayPlaybackStopped += OnRoundSummaryPlaybackStopped;
    }

    private void ShutdownRoundSummary()
    {
        _replayPlayback.ReplayPlaybackStarted -= OnRoundSummaryPlaybackStarted;
        _replayPlayback.ReplayPlaybackStopped -= OnRoundSummaryPlaybackStopped;
    }

    private void OnRoundSummaryPlaybackStarted(MappingDataNode yamlMappingNode, List<object> objects)
    {
        ResetSummarySearch();

        _conHost.RegisterCommand(RoundSummaryCommand,
            Loc.GetString("cmd-replay-round-summary-desc"),
            Loc.GetString("cmd-replay-round-summary-help"),
            RoundSummaryCommandCallback);
    }

    private void OnRoundSummaryPlaybackStopped()
    {
        _conHost.UnregisterCommand(RoundSummaryCommand);
        ResetSummarySearch();
    }

    private void ResetSummarySearch()
    {
        _summaryIndex = null;
        _summaryShell = null;
        _roundEndSearched = false;
        _roundEnd = null;
    }

    private void RoundSummaryCommandCallback(IConsoleShell shell, string argStr, string[] args)
    {
        RequestRoundSummary(shell);
    }

    private void RequestRoundSummary(IConsoleShell? shell = null)
    {
        if (_roundEndSearched || _replayPlayback.Replay is not { Count: > 0 } replay)
        {
            ShowRoundSummary(shell);
            return;
        }

        if (_summaryIndex == null)
        {
            _summaryIndex = replay.Count - 1;
            _summaryCutoff = replay.ReplayTime[^1] - RoundEndSearchWindow;
            _summaryShell = shell;
            if (_summaryButton != null)
                _summaryButton.Disabled = true;
        }

        NotifyReplay(Loc.GetString("replay-observer-round-summary-search"), shell);
    }

    // GetMessages can synchronously load a whole compressed block. Yield after a slow block
    // and cap the number of cached ticks per frame. Keep both hits and misses until the replay stops.
    private void UpdateRoundSummarySearch()
    {
        if (_summaryIndex is not { } index || _replayPlayback.Replay is not { } replay)
            return;

        var watch = RStopwatch.StartNew();
        try
        {
            for (var count = 0; index >= 0 && replay.ReplayTime[index] >= _summaryCutoff; count++, index--)
            {
                if (count >= 256 || count > 0 && watch.Elapsed >= SummaryFrameBudget)
                {
                    _summaryIndex = index;
                    return;
                }

                foreach (var message in replay.GetMessages(index).Messages)
                {
                    if (message is RoundEndMessageEvent roundEnd)
                    {
                        _roundEnd = roundEnd;
                        break;
                    }
                }

                if (_roundEnd != null)
                    break;
            }
        }
        catch (Exception e)
        {
            Log.Error($"Could not read replay messages at index {index}: {e}");
            NotifyReplay(Loc.GetString("replay-observer-round-summary-error"), _summaryShell, error: true);
            FinishSummarySearch();
            return;
        }

        _roundEndSearched = true;
        var shell = _summaryShell;
        FinishSummarySearch();
        ShowRoundSummary(shell);
    }

    private void FinishSummarySearch()
    {
        _summaryIndex = null;
        _summaryShell = null;
        if (_summaryButton != null)
            _summaryButton.Disabled = false;
    }

    private void ShowRoundSummary(IConsoleShell? shell)
    {
        if (_roundEnd == null)
        {
            NotifyReplay(Loc.GetString("replay-observer-round-summary-missing"), shell, error: true);
            return;
        }

        // The controller won't re-open a window for a round it has already shown.
        var controller = _uiManager.GetUIController<RoundEndSummaryUIController>();
        controller.CloseReplaySummary();
        controller.OpenRoundEndSummaryWindow(_roundEnd);
    }
}
