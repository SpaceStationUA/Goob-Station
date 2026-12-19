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

    public GraphicsQualityLevel Measure(GraphicsQualityLevel level, float fps, int minFps)
    {
        if (Stopped || level == GraphicsQualityLevel.Custom)
            return level;

        if (_previous is { } previous)
        {
            _previous = null;
            if (fps < _previousFps * 1.1f)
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
