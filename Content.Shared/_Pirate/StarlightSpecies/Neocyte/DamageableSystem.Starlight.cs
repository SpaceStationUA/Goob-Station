namespace Content.Shared.Damage.Systems;

public sealed partial class DamageableSystem
{
    /// <summary>
    /// Pirate: body-wide healing has already applied the species penalty before being split across limbs.
    /// Direct limb treatments still need that penalty, including when they ignore damage resistances.
    /// </summary>
    internal bool IsApplyingBodyDamage(EntityUid body) => _complexDamageInProgress.Contains(body);

    /// <summary>
    /// Marks a body as applying damage/healing across its parts, so part-level events skip the body's species heal modifier.
    /// </summary>
    /// <returns><see langword="true"/> when this call added the body; only then should it be ended.</returns>
    public bool BeginApplyingBodyDamage(EntityUid body) => _complexDamageInProgress.Add(body);

    public void EndApplyingBodyDamage(EntityUid body)
    {
        // Per-limb changes skip their parent while the batch is active. Publish the total once.
        if (!_complexDamageInProgress.Remove(body)
            || !_bodyQuery.TryComp(body, out var bodyComp)
            || !_damageableQuery.TryComp(body, out var damageable))
            return;

        UpdateComplexBodyDamage((body, bodyComp, damageable), interruptsDoAfters: false, origin: null, ignoreBlockers: false);
    }
}
