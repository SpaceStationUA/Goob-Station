// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Client.Replay.Spectator;
using Content.Shared._Pirate.Replay;
using Content.Shared.Popups;
using Content.Shared.Verbs;
using Robust.Client.Input;
using Robust.Client.Player;
using Robust.Client.Replays.Playback;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;

namespace Content.Client._Pirate.Replay;

/// <summary>
/// Pirate port of Starlight's replay inspection and navigation tools (#6422, #6771, #7136, #7708).
/// Only the local, client-spawned observer can open inspection windows. Spectated players also
/// have ReplaySpectatorComponent, but must not become actors in these windows.
/// </summary>
public sealed partial class ReplayObserverSystem : EntitySystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IReplayPlaybackManager _replayPlayback = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IInputManager _input = default!;

    private bool IsReplayActive => _replayPlayback.Replay != null;

    private EntityUid? Observer =>
        IsReplayActive && _player.LocalEntity is { } uid && IsClientSide(uid) && HasComp<ReplaySpectatorComponent>(uid)
            ? uid
            : null;

    public bool IsViewing() => Observer != null;

    public override void Initialize()
    {
        base.Initialize();

        UpdatesOutsidePrediction = true;
        SubscribeLocalEvent<GetVerbsEvent<Verb>>(OnGetViewerVerbs);
        SubscribeLocalEvent<CloseBoundInterfaceMessage>(OnUiClosedByViewer);
        SubscribeLocalEvent<ReplayLawsComponent, AfterAutoHandleStateEvent>(OnReplayLawsUpdated);

        _replayPlayback.ReplayPlaybackStarted += OnPlaybackStarted;
        _replayPlayback.ReplayPlaybackStopped += OnPlaybackStopped;
        _replayPlayback.BeforeSetTick += BeforeSeek;
        _replayPlayback.ReplayUnpaused += CancelRoundJump;
        InitializeRoundSummary();
        InitializeViewer();
    }

    public override void Shutdown()
    {
        _replayPlayback.ReplayPlaybackStarted -= OnPlaybackStarted;
        _replayPlayback.ReplayPlaybackStopped -= OnPlaybackStopped;
        _replayPlayback.BeforeSetTick -= BeforeSeek;
        _replayPlayback.ReplayUnpaused -= CancelRoundJump;
        ShutdownRoundSummary();
        ShutdownViewer();
        OnPlaybackStopped();
        base.Shutdown();
    }

    private void OnPlaybackStarted(MappingDataNode metadata, List<object> events)
    {
        InitializeSeekBar();
    }

    private void BeforeSeek()
    {
        CancelRoundJump();
        // Entity IDs and the list of connected players may change at the next checkpoint.
        _warpWindow?.Close();
    }

    private void OnPlaybackStopped()
    {
        CancelRoundJump();
        ShutdownSeekBar();
        _releasedSeekBar = null;
        _roundOffset = null;
        DetachRoundTimeControls();
        _warpWindow?.Close();
        _warpWindow = null;
        _viewing.Clear();
        _pendingViews.Clear();
        CloseReports();
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);

        if (!IsReplayActive)
            return;

        UpdateSeekBar();
        if (_pendingJump != null)
            UpdateRoundJump();
        else if (_summaryIndex != null)
            UpdateRoundSummarySearch();

        UpdateRoundTimeWidget();
        UpdateReports(frameTime);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!IsReplayActive)
            return;

        // Playback skips predicted systems, including the UI open/close queues.
        UpdateViewer();
        _ui.Update(frameTime);
        UpdateClosedViews();
    }
}
