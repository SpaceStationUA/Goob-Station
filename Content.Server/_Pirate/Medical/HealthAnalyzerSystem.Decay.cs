// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Atmos.Rotting;
using Content.Shared._Pirate.Medical;
using Content.Shared.Atmos.Rotting;
using Content.Shared.Mobs.Systems;

namespace Content.Server.Medical;

public sealed partial class HealthAnalyzerSystem
{
    [Dependency] private readonly RottingSystem _rot = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    // Starlight #6106. Project the remaining time using the same modifiers as the server tick.
    public DecayReading? GetDecayReading(EntityUid patient)
    {
        if (!TryComp<PerishableComponent>(patient, out var perish)
            || perish.RotAfter <= TimeSpan.Zero
            || !_mobState.IsDead(patient))
            return null;

        var rate = _rot.GetRotRate(patient);
        var paused = !float.IsFinite(rate) || rate <= 0 || !_rot.IsRotProgressing(patient, perish);
        if (TryComp<RottingComponent>(patient, out var rot))
            return new DecayReading(rot.TotalRotTime, true, paused);

        var remaining = perish.RotAfter - perish.RotAccumulator;
        var estimate = paused || remaining <= TimeSpan.Zero ? TimeSpan.Zero : remaining / rate;
        return new DecayReading(estimate, false, paused);
    }
}
