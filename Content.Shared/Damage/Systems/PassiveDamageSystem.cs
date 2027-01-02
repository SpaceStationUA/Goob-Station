using Content.Shared._Shitmed.Body; // Pirate
using Content.Shared._Shitmed.Body.Part; // Pirate
using Content.Shared._Shitmed.Damage; // Pirate
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems; // Pirate
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Components; // Pirate
using Content.Shared.Body.Systems; // Pirate
using Content.Shared.Damage.Components;
using Content.Shared._Pirate.StarlightSpecies.Neocyte; // Pirate
using Content.Shared.FixedPoint; // Pirate
using Content.Shared.Mobs.Components;
using Robust.Shared.Timing;
using Robust.Shared.Containers; // Pirate

namespace Content.Shared.Damage.Systems;

public sealed class PassiveDamageSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!; // Pirate
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedBodySystem _body = default!; // Pirate
    [Dependency] private readonly WoundSystem _wounds = default!; // Pirate

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PassiveDamageComponent, MapInitEvent>(OnPendingMapInit);
    }

    private void OnPendingMapInit(EntityUid uid, PassiveDamageComponent component, MapInitEvent args)
    {
        component.NextDamage = _timing.CurTime + TimeSpan.FromSeconds(component.Interval);
    }

    // Every tick, attempt to damage entities
    private void OriginalTimer(float frameTime)
    {
        base.Update(frameTime);
        var curTime = _timing.CurTime;

        // Go through every entity with the component
        var query = EntityQueryEnumerator<PassiveDamageComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var comp, out var damage))
        {
            // Make sure they're up for a damage tick
            if (comp.NextDamage > curTime)
                continue;

            if (comp.DamageCap != 0 && damage.TotalDamage >= comp.DamageCap)
                continue;

            // Set the next time they can take damage
            comp.NextDamage = curTime + TimeSpan.FromSeconds(comp.Interval);

            if (comp.PauseWhenStored && _containers.IsEntityInContainer(uid)) // Pirate
                continue;

            // Goobstation
            if (comp.AllowedStates == null || !TryComp<MobStateComponent>(uid, out var mobState))
            {
                _damageable.TryChangeDamage(uid, comp.Damage, true, false);
                continue; // Pirate: the other entities still need their ticks.
            }

            // Damage them
            foreach (var allowedState in comp.AllowedStates)
            {
                if (allowedState != mobState.CurrentState)
                    continue;

                // Pirate: splitting over the body parts rounds small heals down to zero.
                if (TryApplyPassiveHealing((uid, damage), comp))
                    continue;

                _damageable.ChangeDamage((uid, damage), comp.Damage, true, false, targetPart: TargetBodyPart.All, splitDamage: comp.SplitBehavior); // Goob - Shitmed Change
            }
        }
    }

    public static bool BaselineTimers;
    public override void Update(float frameTime)
    {
        if (BaselineTimers) { OriginalTimer(frameTime); return; }
        base.Update(frameTime);
        var curTime = _timing.CurTime;

        // Pirate: resolve damage and pause state only when the interval has elapsed.
        var query = AllEntityQuery<PassiveDamageComponent>();
        var damageable = GetEntityQuery<DamageableComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.NextDamage > curTime ||
                !TryComp<MetaDataComponent>(uid, out var meta) || meta.EntityPaused ||
                !damageable.TryGetComponent(uid, out var damage))
                continue;

            if (comp.DamageCap != 0 && damage.TotalDamage >= comp.DamageCap)
                continue;

            // Set the next time they can take damage
            comp.NextDamage = curTime + TimeSpan.FromSeconds(comp.Interval);

            if (comp.PauseWhenStored && _containers.IsEntityInContainer(uid)) // Pirate
                continue;

            // Goobstation
            if (comp.AllowedStates == null || !TryComp<MobStateComponent>(uid, out var mobState))
            {
                _damageable.TryChangeDamage(uid, comp.Damage, true, false);
                continue; // Pirate: the other entities still need their ticks.
            }

            // Damage them
            foreach (var allowedState in comp.AllowedStates)
            {
                if (allowedState != mobState.CurrentState)
                    continue;

                // Pirate: splitting over the body parts rounds small heals down to zero.
                if (TryApplyPassiveHealing((uid, damage), comp))
                    continue;

                _damageable.ChangeDamage((uid, damage), comp.Damage, true, false, targetPart: TargetBodyPart.All, splitDamage: comp.SplitBehavior); // Goob - Shitmed Change
            }
        }
    }

    /// <summary>
    /// Pirate: applies healing that is too small for one split tick on a complex body.
    /// Each part receives the same share, so one remainder per damage type is enough.
    /// </summary>
    /// <returns><see langword="true"/> when the damage was fully handled here.</returns>
    private bool TryApplyPassiveHealing(Entity<DamageableComponent> ent, PassiveDamageComponent comp)
    {
        if (comp.Damage.DamageDict.Count == 0)
            return false;

        foreach (var (_, value) in comp.Damage.DamageDict)
        {
            if (value >= FixedPoint2.Zero)
                return false;
        }

        if (!TryComp<BodyComponent>(ent, out var body) || body.BodyType != BodyType.Complex)
            return false;

        // None applies the full amount to every part and SplitExplosion uses explosion
        // multipliers, so both must stay with the normal damage system.
        if (comp.SplitBehavior is SplitDamageBehavior.None or SplitDamageBehavior.SplitExplosion)
            return false;

        if (_damageable.IsNoOpHeal(ent, comp.Damage))
            return true;

        var damagedOnly = comp.SplitBehavior is SplitDamageBehavior.SplitEnsureAllDamaged
            or SplitDamageBehavior.SplitEnsureAllDamagedAndOrganic;
        var organicOnly = comp.SplitBehavior is SplitDamageBehavior.SplitEnsureAllOrganic
            or SplitDamageBehavior.SplitEnsureAllDamagedAndOrganic;
        var ensureAll = comp.SplitBehavior is SplitDamageBehavior.SplitEnsureAll
            or SplitDamageBehavior.SplitEnsureAllDamaged
            or SplitDamageBehavior.SplitEnsureAllOrganic
            or SplitDamageBehavior.SplitEnsureAllDamagedAndOrganic;

        var parts = new List<Entity<DamageableComponent>>(12);
        foreach (var (part, bodyPart) in _body.GetBodyChildren(ent, body))
        {
            if (!TryComp<DamageableComponent>(part, out var partDamageable))
                continue;

            if (damagedOnly && partDamageable.TotalDamage <= FixedPoint2.Zero)
                continue;

            if (organicOnly && bodyPart.PartComposition != BodyPartComposition.Organic)
                continue;

            parts.Add((part, partDamageable));
        }

        if (parts.Count == 0)
            return true;

        // The normal path raises this on the body before splitting damage over its parts.
        var before = new BeforeDamageChangedEvent(new DamageSpecifier(comp.Damage));
        RaiseLocalEvent(ent.Owner, ref before);
        if (before.Cancelled)
            return true;

        // Least damaged parts first, so surplus healing moves to more damaged parts.
        parts.Sort(static (a, b) => a.Comp.TotalDamage.CompareTo(b.Comp.TotalDamage));

        var speciesHealModifier = TryComp<UniversalHealModifierComponent>(ent, out var healModifier)
            ? healModifier.Modifier
            : 1f;
        var healMultiplier = _damageable.UniversalAllHealModifier * speciesHealModifier;
        if (healMultiplier <= 0f)
            return true;

        var damagedParts = ensureAll ? new List<Entity<DamageableComponent>>(parts.Count) : null;
        var partHeal = new DamageSpecifier();
        var bodyDamageStarted = false;
        try
        {
            foreach (var (type, value) in comp.Damage.DamageDict)
            {
                var typeParts = parts;
                if (damagedParts != null)
                {
                    damagedParts.Clear();
                    foreach (var part in parts)
                    {
                        if (part.Comp.Damage.DamageDict.GetValueOrDefault(type) > FixedPoint2.Zero)
                            damagedParts.Add(part);
                    }

                    typeParts = damagedParts;
                    if (typeParts.Count == 0)
                        continue;
                }

                // Remainder is the total budget for this type, so it survives part count changes.
                comp.HealingRemainder.TryGetValue(type, out var remainder);
                var total = remainder + value.Float();
                var perPart = total / typeParts.Count * healMultiplier;

                // Damage stores whole hundredths only, so the fraction waits for the next tick.
                var cents = (int) (perPart * 100f);
                if (cents == 0)
                {
                    comp.HealingRemainder[type] = total;
                    continue;
                }

                var heal = FixedPoint2.FromCents(cents);
                var basePerPart = heal.Float() / healMultiplier;
                comp.HealingRemainder[type] = total - basePerPart * typeParts.Count;

                var surplus = FixedPoint2.Zero;
                partHeal.DamageDict.Clear();
                foreach (var part in typeParts)
                {
                    var requested = heal + surplus;
                    if (requested >= FixedPoint2.Zero)
                        break;

                    partHeal.DamageDict[type] = requested;
                    // Keep the split and carry unused healing forward without running damage on healthy parts.
                    if (_damageable.IsNoOpHeal(part, partHeal))
                    {
                        surplus = requested;
                        continue;
                    }

                    if (!bodyDamageStarted)
                        bodyDamageStarted = _damageable.BeginApplyingBodyDamage(ent.Owner);

                    // Pirate: this single-type heal may also reduce residual wounds after stored damage is gone.
                    var severity = _wounds.GetWoundableSeverityPoint(part.Owner);
                    var result = _damageable.ChangeDamage(part.Owner, partHeal, ignoreResistances: true, interruptsDoAfters: false, canMiss: false, ignoreGlobalModifiers: true);
                    var storedHealed = -result.DamageDict.GetValueOrDefault(type);
                    var woundHealed = severity - _wounds.GetWoundableSeverityPoint(part.Owner);
                    var spent = FixedPoint2.Max(storedHealed, woundHealed);
                    surplus = FixedPoint2.Clamp(requested + spent, requested, FixedPoint2.Zero);
                }
            }
        }
        finally
        {
            if (bodyDamageStarted)
                _damageable.EndApplyingBodyDamage(ent.Owner);
        }

        return true;
    }
}
