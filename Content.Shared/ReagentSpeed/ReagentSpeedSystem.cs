// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint; // Pirate

namespace Content.Shared.ReagentSpeed;

public sealed class ReagentSpeedSystem : EntitySystem
{
    [Dependency] private readonly SharedSolutionContainerSystem _solution = default!;

    /// <summary>
    /// Consumes reagents and modifies the duration.
    /// This can be production time firing delay etc.
    /// </summary>
    public TimeSpan ApplySpeed(Entity<ReagentSpeedComponent?> ent, TimeSpan time)
        => CalculateSpeed(ent, time, true);

    // Pirate: preview the next print without consuming lubricant.
    public float PreviewMultiplier(Entity<ReagentSpeedComponent?> ent) =>
        (float) CalculateSpeed(ent, TimeSpan.FromSeconds(1), false).TotalSeconds;

    public bool IsSpeedSolution(EntityUid uid, string solution) =>
        TryComp<ReagentSpeedComponent>(uid, out var speed) && speed.Solution == solution;

    private TimeSpan CalculateSpeed(Entity<ReagentSpeedComponent?> ent, TimeSpan time, bool consume)
    {
        if (!Resolve(ent, ref ent.Comp, false))
            return time;

        if (!_solution.TryGetSolution(ent.Owner, ent.Comp.Solution, out _, out var solution))
            return time;

        foreach (var (reagent, fullModifier) in ent.Comp.Modifiers)
        {
            var used = consume // Pirate
                ? solution.RemoveReagent(reagent, ent.Comp.Cost)
                : FixedPoint2.Min(solution.GetTotalPrototypeQuantity(reagent), ent.Comp.Cost);
            var efficiency = (used / ent.Comp.Cost).Float();
            // scale the speed modifier so microdosing has less effect
            var reduction = (1f - fullModifier) * efficiency;
            var modifier = 1f - reduction;
            time *= modifier;
        }

        return time;
    }
}
