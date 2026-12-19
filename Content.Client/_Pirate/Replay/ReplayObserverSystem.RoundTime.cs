// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using System.Globalization;
using Content.Client.Replay;
using Content.Shared._Pirate.Replay;
using Robust.Client.Replays.UI;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Console;
using Robust.Shared.Serialization.Markdown.Value;

namespace Content.Client._Pirate.Replay;

// Round time (from round start) in the replay control widget, plus a box to jump to one. The widget is engine UI, but its
// controls are public, so these are added into its layout rather than changing it.
public sealed partial class ReplayObserverSystem
{
    [Dependency] private readonly ContentReplayPlaybackManager _contentReplay = default!;

    private const string RoundTimeFormat = @"mm\:ss";
    private const double MaxRoundSeconds = 100 * 24 * 60 * 60;

    // Far past any server's uptime. Replay times beyond it are corrupt, and adding them together could overflow.
    private static readonly TimeSpan _maxReplayTime = TimeSpan.FromDays(3650);

    private sealed record RoundJump(int Index, string Clock, IConsoleShell? Shell);
    private RoundJump? _pendingJump;

    private ReplayControlWidget? _roundTimeWidget;
    private Label? _roundTimeLabel;
    private LineEdit? _jumpEdit;
    private Button? _jumpButton;
    private Button? _warpsButton;
    private Button? _summaryButton;
    private TimeSpan? _roundOffset;
    private (long Seconds, bool Negative)? _lastShownSecond;

    /// <summary>
    /// Server time the round started, or the recording start for replays without it, which matches for auto-recorded rounds.
    /// </summary>
    private TimeSpan _roundStart
    {
        get
        {
            if (_replayPlayback.Replay is not { } replay)
                return TimeSpan.Zero;

            // With corrupt replay times, round time is left equal to replay time so no offset gets added.
            if (replay.StartTime < TimeSpan.Zero
                || replay.StartTime > _maxReplayTime
                || (replay.Duration is { } length && (length < TimeSpan.Zero || length > _maxReplayTime)))
            {
                return replay.StartTime;
            }

            // A stored round start after the recording start can't be right, and would throw off the jump math.
            if (replay.YamlData.TryGet(ReplayRoundTime.MetaKeyRoundStart, out ValueDataNode? node)
                && long.TryParse(node.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ticks)
                && ticks >= 0
                && ticks <= replay.StartTime.Ticks)
            {
                return TimeSpan.FromTicks(ticks);
            }

            // Lobby recordings only have it in the final metadata, and it falls within the recording.
            if (_contentReplay.FinalRoundStart is { } final
                && final >= TimeSpan.Zero
                && replay.Duration is { } duration
                && final - replay.StartTime <= duration)
            {
                return final;
            }

            return replay.StartTime;
        }
    }

    /// <summary>
    /// Jumps to a round time like "1:23:45", "23:45" or "45".
    /// </summary>
    public void JumpToRoundTime(string text, IConsoleShell? shell = null)
    {
        if (_replayPlayback.Replay is not { Count: > 0 } replay)
        {
            NotifyReplay(Loc.GetString("replay-observer-jump-not-replay"), shell, error: true);
            return;
        }

        if (!TryParseRoundTime(text, out var roundTime))
        {
            NotifyReplay(Loc.GetString("replay-observer-jump-invalid", ("time", text)), shell, error: true);
            return;
        }

        var offset = _roundOffset ??= replay.StartTime - _roundStart;
        var target = ReplayPosition(roundTime, offset, replay.Duration ?? replay.ReplayTime[^1]);
        _replayPlayback.Playing = false;
        _replayPlayback.ScrubbingTarget = null;
        var index = FirstTickAtOrAfter(replay.ReplayTime, _replayPlayback.GetIndex(target), target);
        _pendingJump = new RoundJump(index, FormatRoundTime(replay.ReplayTime[index] + offset), shell);
    }

    // The engine rounds down, so at 30 Hz a seek to 45 seconds could pause at 44.999955.
    internal static int FirstTickAtOrAfter(TimeSpan[] times, int index, TimeSpan target)
    {
        return index + 1 < times.Length && times[index] < target ? index + 1 : index;
    }

    // Positive offsets mean a recording started mid-round. Negative offsets include the lobby.
    internal static TimeSpan ReplayPosition(TimeSpan roundTime, TimeSpan offset, TimeSpan duration)
    {
        var target = roundTime - offset;
        if (target < TimeSpan.Zero || duration < TimeSpan.Zero)
            return TimeSpan.Zero;

        return target > duration ? duration : target;
    }

    private void CancelRoundJump() => _pendingJump = null;

    // The engine limits each SetIndex call to replay.max_scrub_time. Keep the target ourselves because
    // the replay widget clears ScrubbingTarget every frame and the engine would also advance it each tick.
    private void UpdateRoundJump()
    {
        if (_pendingJump is not { } jump)
            return;

        _pendingJump = null;
        if (_replayPlayback.Replay is not { } replay || _replayPlayback.Playing
            || _replayPlayback.ScrubbingTarget != null || _roundTimeWidget?.TickSlider.Grabbed == true)
            return;

        var before = replay.CurrentIndex;
        try
        {
            _replayPlayback.SetIndex(jump.Index);
            if (_replayPlayback.Replay != replay || _pendingJump != null)
                return;

            if (replay.CurrentIndex == jump.Index)
            {
                NotifyReplay(Loc.GetString("replay-observer-jump-done", ("time", jump.Clock)), jump.Shell);
                return;
            }

            if (replay.CurrentIndex != before && _replayPlayback.ScrubbingTarget == jump.Index)
            {
                _pendingJump = jump;
                return;
            }

            Log.Warning($"Replay seek to index {jump.Index} stopped at {replay.CurrentIndex}.");
        }
        catch (Exception e)
        {
            Log.Error($"Replay seek to index {jump.Index} failed: {e}");
        }
        finally
        {
            if (_replayPlayback.Replay == replay && _replayPlayback.ScrubbingTarget == jump.Index)
                _replayPlayback.ScrubbingTarget = null;
        }

        NotifyReplay(Loc.GetString("replay-observer-jump-failed", ("time", jump.Clock)), jump.Shell, error: true);
    }

    private void NotifyReplay(string message, IConsoleShell? shell, bool error = false)
    {
        if (shell == null)
            _popup.PopupCursor(message);
        else if (error)
            shell.WriteError(message);
        else
            shell.WriteLine(message);
    }

    private void UpdateRoundTimeWidget()
    {
        var widget = _uiManager.ActiveScreen?.GetWidget<ReplayControlWidget>();
        if (widget != _roundTimeWidget)
            AttachRoundTimeControls(widget);

        if (widget == null || _roundTimeLabel == null || _replayPlayback.Replay is not { CurrentIndex: >= 0 } replay)
            return;

        var offset = _roundOffset ??= replay.StartTime - _roundStart;
        var position = widget.TickSlider.Grabbed
            ? TimeSpan.FromSeconds(widget.TickSlider.Value)
            : replay.CurrentReplayTime;
        var current = position + offset;
        var second = (current.Ticks / TimeSpan.TicksPerSecond, current < TimeSpan.Zero);
        if (_lastShownSecond == second)
            return;

        _lastShownSecond = second;
        var end = replay.Duration is { } duration ? FormatRoundTime(duration + offset) : "—";
        _roundTimeLabel.Text = Loc.GetString("replay-observer-round-time", ("current", FormatRoundTime(current)), ("end", end));
    }

    private void AttachRoundTimeControls(ReplayControlWidget? widget)
    {
        DetachRoundTimeControls();
        _roundTimeWidget = widget;

        if (widget?.ServerTimeLabel.Parent is not { } labels || widget.StopButton.Parent is not { } buttons)
            return;

        _roundTimeLabel = new Label();
        labels.AddChild(_roundTimeLabel);
        _roundTimeLabel.SetPositionInParent(widget.ServerTimeLabel.GetPositionInParent() + 1);

        _jumpEdit = new LineEdit
        {
            PlaceHolder = Loc.GetString("replay-observer-jump-placeholder"),
            ToolTip = Loc.GetString("replay-observer-jump-tooltip"),
            MinWidth = 90,
            Margin = new Thickness(8, 0, 0, 0),
        };
        _jumpEdit.OnTextEntered += args => JumpFromBox(args.Text);

        _jumpButton = new Button
        {
            Text = Loc.GetString("replay-observer-jump-button"),
            ToolTip = Loc.GetString("replay-observer-jump-tooltip"),
        };
        _jumpButton.OnPressed += _ => JumpFromBox(_jumpEdit.Text);

        buttons.AddChild(_jumpEdit);
        buttons.AddChild(_jumpButton);

        _warpsButton = new Button { Text = Loc.GetString("replay-observer-warps-button") };
        _warpsButton.OnPressed += _ => OpenWarps();
        buttons.AddChild(_warpsButton);
        _summaryButton = new Button { Text = Loc.GetString("replay-observer-round-summary-button") };
        _summaryButton.OnPressed += _ => RequestRoundSummary();
        _summaryButton.Disabled = _summaryIndex != null;
        buttons.AddChild(_summaryButton);
    }

    private void DetachRoundTimeControls()
    {
        _roundTimeLabel?.Orphan();
        _jumpEdit?.Orphan();
        _jumpButton?.Orphan();
        _warpsButton?.Orphan();
        _summaryButton?.Orphan();
        _warpsButton = null;
        _summaryButton = null;
        _roundTimeLabel = null;
        _jumpEdit = null;
        _jumpButton = null;
        _lastShownSecond = null;
        _roundTimeWidget = null;
    }

    private void JumpFromBox(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return;

        JumpToRoundTime(text.Trim());
        _jumpEdit?.ReleaseKeyboardFocus();
    }

    // "h:mm:ss", "m:ss" or "s". TimeSpan.Parse would read "23:45" as hours and minutes.
    internal static bool TryParseRoundTime(string text, out TimeSpan time)
    {
        time = TimeSpan.Zero;
        var parts = text.Split(':', StringSplitOptions.None);
        if (parts.Length is < 1 or > 3)
            return false;

        var seconds = 0d;
        foreach (var part in parts)
        {
            if (!double.TryParse(part, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || !double.IsFinite(value)
                || value < 0)
            {
                return false;
            }

            seconds = (seconds * 60) + value;
        }

        // Far past any replay, and far enough from TimeSpan's limit that adding the round start can't overflow.
        if (seconds > MaxRoundSeconds)
            return false;

        time = TimeSpan.FromSeconds(seconds);
        return true;
    }

    // Total hours, so replays past a day don't wrap back to 00.
    internal static string FormatRoundTime(TimeSpan time)
    {
        var duration = time.Duration();
        var text = $"{(long) duration.TotalHours:00}:{duration.ToString(RoundTimeFormat)}";
        return time < TimeSpan.Zero ? "-" + text : text;
    }
}
