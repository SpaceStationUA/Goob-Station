// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.GameTicking;
using Content.Shared._Pirate.CCVars;
using Robust.Server.Player;
using Robust.Shared;
using Robust.Shared.Configuration;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.GameTicking;

internal sealed class DynamicTickrateManager
{
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IEntitySystemManager _systems = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TickrateController _controller;
    private GameTicker? _gameTicker;
    private TimeSpan _batchStart;
    private TimeSpan _lowStateStart;
    private int _batchTicks;
    private int _pendingLowRate;
    private bool _lowStatePending;
    private bool _lowRateActive;

    public void BeginTick()
    {
        // The engine can run several catch-up ticks before a single frame update.
        if (_batchTicks++ == 0)
            _batchStart = _timing.RealTime;
    }

    public void EndTickBatch()
    {
        // Only use real frame boundaries. Manually stepped loops can still be in simulation here.
        if (_timing.InSimulation)
        {
            _batchTicks = 0;
            _controller = default;
            return;
        }

        if (_batchTicks == 0)
            return;

        var now = _timing.RealTime;
        var ticks = _batchTicks;
        _batchTicks = 0;

        if (!_cfg.GetCVar(PirateVars.DynamicTickrateEnabled) || _timing.TimeScale != 1f)
        {
            ResetState();
            return;
        }

        var max = Math.Clamp(_cfg.GetCVar(PirateVars.DynamicTickrateMax), 10, 120);
        var min = Math.Clamp(_cfg.GetCVar(PirateVars.DynamicTickrateMin), 10, max);
        var idleRate = Math.Clamp(_cfg.GetCVar(PirateVars.DynamicTickrateIdleRate), 10, max);
        var lobbyRate = Math.Clamp(_cfg.GetCVar(PirateVars.DynamicTickrateLobbyRate), 10, max);
        var idleDelay = Math.Max(0, _cfg.GetCVar(PirateVars.DynamicTickrateIdleDelaySeconds));

        var players = _players.PlayerCount;
        _gameTicker ??= _systems.GetEntitySystem<GameTicker>();
        var inRound = _gameTicker.RunLevel == GameRunLevel.InRound;
        var rate = _timing.TickRate;

        if (players > 0 && inRound)
        {
            _lowStatePending = false;

            // Snap back to the configured baseline immediately as soon as the round is active again.
            if (_lowRateActive)
            {
                _lowRateActive = false;
                _controller = default;
                if (rate != min)
                    _cfg.SetCVar(CVars.NetTickrate, min);
                return;
            }

            // While paused there are no simulation batches to measure; keep the current rate.
            if (_timing.Paused)
                return;

            var target = _controller.Observe(now, now - _batchStart, ticks, rate, min, max);

            // Change the replicated CVar between ticks so clients rebase time at the same tick.
            if (target != rate)
                _cfg.SetCVar(CVars.NetTickrate, target);
            return;
        }

        _controller = default;

        // Empty servers use the idle rate; a populated lobby uses the lobby rate.
        var lowTarget = players == 0 ? idleRate : lobbyRate;

        if (_lowRateActive)
        {
            // Player count changes between idle and lobby are applied immediately.
            if (rate != lowTarget)
                _cfg.SetCVar(CVars.NetTickrate, lowTarget);
            return;
        }

        if (!_lowStatePending || _pendingLowRate != lowTarget)
        {
            _lowStatePending = true;
            _pendingLowRate = lowTarget;
            _lowStateStart = now;
        }

        if ((now - _lowStateStart).TotalSeconds < idleDelay)
            return;

        _lowRateActive = true;
        if (rate != lowTarget)
            _cfg.SetCVar(CVars.NetTickrate, lowTarget);
    }

    private void ResetState()
    {
        _controller = default;
        _lowStatePending = false;
        _lowRateActive = false;
        _pendingLowRate = 0;
    }
}
