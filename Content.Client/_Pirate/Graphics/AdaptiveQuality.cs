// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Rinary1, #7701)
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.CCVars;

namespace Content.Client._Pirate.Graphics;

/// <summary>
/// Evaluates consecutive 8-second samples. If lowering quality didn't help,
/// restore the previous preset and stop adapting for the current character.
/// </summary>
public sealed class AdaptiveQuality
{
    private int _slowWindows;
    private GraphicsQualityLevel? _previous;
    private float _previousFps;

    public bool Stopped { get; private set; }

    public void Reset()
    {
        _slowWindows = 0;
        _previous = null;
        Stopped = false;
    }

    internal static float TargetFps(int minFps, bool vsync, int maxFps)
    {
        // Robust ignores the software cap with VSync. Allow a little timing jitter at the cap.
        maxFps = Math.Clamp(maxFps, 0, 10_000);
        return !vsync && maxFps > 0 && maxFps <= minFps ? maxFps * 0.98f : minFps;
    }

    public GraphicsQualityLevel Measure(GraphicsQualityLevel level, float fps, float minFps)
    {
        if (Stopped || level == GraphicsQualityLevel.Custom)
            return level;

        if (_previous is { } previous)
        {
            _previous = null;
            // Reaching the target is enough, even if we started just below it.
            if (fps < minFps && fps < _previousFps * 1.1f)
            {
                Stopped = true;
                return previous;
            }
        }

        if (fps >= minFps || level == GraphicsQualityLevel.Low)
        {
            _slowWindows = 0;
            return level;
        }

        if (++_slowWindows < 3)
            return level;

        _slowWindows = 0;
        _previous = level;
        _previousFps = fps;
        return level - 1;
    }
}
