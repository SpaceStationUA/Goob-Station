// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Starlight #7702, using the authoritative timing of the current print.

using Content.Shared.Lathe;
using Robust.Shared.Timing;

namespace Content.Client.Lathe.UI;

public sealed partial class LatheMenu
{
    [Dependency] private readonly IGameTiming _printTiming = default!;

    private TimeSpan _started;
    private TimeSpan _duration;
    private float _nextPrintMultiplier = 1f;

    internal void SetPrintTiming(LatheUpdateState state)
    {
        _started = state.PrintStarted;
        _duration = state.PrintDuration;
        _nextPrintMultiplier = state.NextPrintMultiplier;
        PrintProgress.Visible = _duration > TimeSpan.Zero;
        UpdatePrintProgress();
    }

    private void UpdatePrintProgress()
    {
        if (PrintProgress.Visible)
            PrintProgress.Value = PrintFraction(_printTiming.CurTime - _started, _duration);
    }

    internal static float PrintFraction(TimeSpan elapsed, TimeSpan duration) =>
        duration <= TimeSpan.Zero ? 0f : (float) Math.Clamp(elapsed / duration, 0d, 1d);
}
