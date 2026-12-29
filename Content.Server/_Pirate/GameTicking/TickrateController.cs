// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.GameTicking;

internal struct TickrateController
{
    private const int Step = 5;
    private const int WindowSeconds = 3;
    private const int OverloadedWindows = 2;
    private const int RecoveryWindows = 10;

    private (int Rate, int Min, int Max) _settings;
    private TimeSpan _windowStart;
    private TimeSpan _busy;
    private int _ticks;
    private int _overloaded;
    private int _recovering;
    private double _missingTicks;

    public int Observe(TimeSpan now, TimeSpan work, int ticks, int rate, int min, int max)
    {
        max = Math.Clamp(max, 10, 120);
        min = Math.Clamp(min, 10, max);
        if (_settings != (rate, min, max))
        {
            // Discard mixed samples after a manual change or a rate adjustment.
            this = new TickrateController { _settings = (rate, min, max), _windowStart = now };
            return Math.Clamp(rate, min, max);
        }

        _busy += work;
        _ticks += ticks;
        var elapsed = (now - _windowStart).TotalSeconds;
        if (elapsed <= 0 || elapsed < WindowSeconds)
            return rate;

        var expectedTicks = elapsed * rate;
        var deficit = expectedTicks - _ticks;

        if (_ticks <= 0)
        {
            // No tick work was observed in the window (CPU steal / scheduler stall).
            _overloaded++;
            _recovering = 0;
            _missingTicks = 0;
            _windowStart = now;
            _busy = TimeSpan.Zero;
            _ticks = 0;
            return _overloaded >= OverloadedWindows ? Math.Max(rate - Step, min) : rate;
        }

        // Wall throughput catches work outside the tick batch and time lost to scheduling.
        var meanSeconds = _busy.TotalSeconds / _ticks;
        _windowStart = now;
        _busy = TimeSpan.Zero;
        _ticks = 0;

        var overloaded = deficit > expectedTicks * 0.05 || meanSeconds * rate >= 0.92;
        _overloaded = overloaded ? _overloaded + 1 : 0;

        // Require spare capacity at the proposed rate to prevent oscillation.
        var higher = Math.Min(rate + Step, max);
        if (overloaded || higher == rate || meanSeconds * higher > 0.80)
        {
            _recovering = 0;
            _missingTicks = 0;
            return _overloaded >= OverloadedWindows ? Math.Max(rate - Step, min) : rate;
        }

        // Allow catch-up across window boundaries, but never raise TPS while steadily falling behind.
        _missingTicks += deficit;
        if (++_recovering < RecoveryWindows)
            return rate;

        var keepingUp = _missingTicks <= 1;
        _recovering = 0;
        _missingTicks = 0;
        return keepingUp ? higher : rate;
    }
}
