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
    private TimeSpan _batchStart;
    private int _batchTicks;

    public void BeginTick()
    {
        // The engine can run several catch-up ticks before a single frame update.
        if (_batchTicks++ == 0)
            _batchStart = _timing.RealTime;
    }

    public void EndTickBatch()
    {
        // Only use real frame boundaries. Manually stepped loops can still be in simulation here.
        if (_timing.Paused || _timing.InSimulation)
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
        if (!_cfg.GetCVar(PirateVars.DynamicTickrateEnabled) ||
            _timing.TimeScale != 1f ||
            _players.PlayerCount == 0 ||
            _systems.GetEntitySystem<GameTicker>().RunLevel != GameRunLevel.InRound)
        {
            _controller = default;
            return;
        }

        var rate = _timing.TickRate;
        var target = _controller.Observe(now, now - _batchStart, ticks, rate,
            _cfg.GetCVar(PirateVars.DynamicTickrateMin),
            _cfg.GetCVar(PirateVars.DynamicTickrateMax));

        // Change the replicated CVar between ticks so clients rebase time at the same tick.
        if (target != rate)
            _cfg.SetCVar(CVars.NetTickrate, target);
    }
}
