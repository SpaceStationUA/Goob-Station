// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from ss14Starlight/space-station-14 #7683 for Pirate's sleep and wound systems.

using Content.Shared._DV.Carrying;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Bed.Sleep;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Sound.Components;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.Felionoid;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class RegenerativeSleepComponent : Component
{
    [DataField(required: true)]
    public SoundSpecifier PurrSound = default!;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextHeal;

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer)), AutoPausedField]
    public TimeSpan NextPurr;
}

public sealed class RegenerativeSleepSystem : EntitySystem
{
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly StatusEffectsSystem _effects = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly string[] HealTypes = ["Heat", "Cold", "Blunt", "Slash", "Piercing", "Bloodloss"];

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<RegenerativeSleepComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.NextHeal > now)
                continue;

            comp.NextHeal = now + TimeSpan.FromSeconds(1);
            if (!_mob.IsAlive(uid) || _effects.HasEffectComp<ForcedSleepingStatusEffectComponent>(uid))
                continue;

            // Pirate has ordinary sleep and forced sleep, without Starlight's sleepiness system.
            var sleeping = HasComp<SleepingComponent>(uid);
            var healing = sleeping && Heal(uid, uid);
            if (GetHolder(uid) is { } holder && !TerminatingOrDeleted(holder) && !_mob.IsDead(holder))
                healing |= Heal(holder, uid);

            if (!healing)
                continue;

            // Delay only the current sleep sound. Waking up removes the sound component.
            if (sleeping && TryComp<SpamEmitSoundComponent>(uid, out var snore) && snore.NextSound <= comp.NextHeal)
            {
                snore.NextSound = comp.NextHeal + TimeSpan.FromSeconds(1);
                Dirty(uid, snore);
            }

            if (comp.NextPurr > now)
                continue;

            comp.NextPurr = now + TimeSpan.FromSeconds(_random.NextFloat(4f, 8f));
            _audio.PlayPvs(comp.PurrSound, uid, comp.PurrSound.Params.WithVariation(0.125f));
            _popup.PopupEntity(Loc.GetString("regenerative-sleep-purring"), uid);
        }
    }

    private EntityUid? GetHolder(EntityUid uid)
    {
        // Carrying uses virtual items in both hands. Piggyback riders are not held.
        if (TryComp<BeingCarriedComponent>(uid, out var carried))
            return carried.Piggyback ? null : carried.Carrier;

        return _containers.TryGetContainingContainer(uid, out var container) && _hands.IsHolding(container.Owner, uid)
            ? container.Owner
            : null;
    }

    private bool Heal(EntityUid target, EntityUid source)
    {
        if (!TryComp<DamageableComponent>(target, out var damageable))
            return false;

        // Pirate has no MixMax damage specifier. Share one point across the eligible damage types.
        var remaining = FixedPoint2.New(1);
        DamageSpecifier? heal = null;
        string? lastType = null;
        foreach (var type in HealTypes)
        {
            if (!damageable.Damage.DamageDict.TryGetValue(type, out var amount) || amount <= 0)
                continue;

            var take = FixedPoint2.Min(remaining, amount);
            heal ??= new DamageSpecifier();
            lastType = type;
            heal.DamageDict[type] = -take;
            remaining -= take;
            if (remaining <= 0)
                break;
        }

        // Apply healing modifiers before clamping the last fractional wound (e.g. NeoFelionoid).
        var healed = false;
        if (heal != null && lastType != null)
        {
            heal.DamageDict[lastType] -= remaining;
            healed = _damage.TryChangeDamage((target, damageable), heal, true, origin: source,
                targetPart: TargetBodyPart.All, splitDamage: SplitDamageBehavior.SplitEnsureAllDamaged);
        }

        if (TryComp<BloodstreamComponent>(target, out var blood) && blood.BleedAmount > 0f)
            healed |= _bloodstream.TryModifyBleedAmount((target, blood), -0.25f);
        return healed;
    }
}
