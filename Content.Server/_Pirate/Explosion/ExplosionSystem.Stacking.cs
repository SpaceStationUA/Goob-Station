// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server.Explosion.EntitySystems;

public sealed partial class ExplosionSystem
{
    /// <summary>
    /// Extra damage of every stacking charge after the first one, as a share of a single charge.
    /// </summary>
    private const float StackingBonus = 0.5f;

    /// <summary>
    /// Adds another stacking charge to a queued explosion.
    /// The blast is roughly a cone: its volume follows peak * radius^2 and its slope follows peak / radius.
    /// For n charges the radius is cbrt(n) times that of one, as with ordinary combined explosions,
    /// while the peak intensity, and so the damage, grows by 1 + <see cref="StackingBonus"/> with every charge.
    /// </summary>
    private static void StackExplosion(QueuedExplosion queued, float totalIntensity)
    {
        var charges = queued.Charges + totalIntensity / queued.ChargeIntensity;
        var peak = StackedPeak(charges) / StackedPeak(queued.Charges);
        var radius = MathF.Cbrt(charges / queued.Charges);

        queued.Charges = charges;
        queued.MaxTileIntensity *= peak;
        queued.Slope *= peak / radius;
        queued.TotalIntensity *= peak * radius * radius;
    }

    private static float StackedPeak(float charges)
    {
        return charges + StackingBonus * (charges - 1);
    }
}
