// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.Contamination;
using Content.Server._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language.Events;
using Content.Shared._Lavaland.Legion;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Bed.Sleep;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Audio.Systems;
using Content.Shared.StatusEffect;
using Robust.Shared.Utility;
using Content.Shared.Prototypes;
using Content.Shared.Random;
using Content.Shared.Timing;
using System.Linq;

namespace Content.Server._Lavaland.Legion;

public sealed class LegionCoreUseSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedBloodstreamSystem _bloodstream = default!;
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly TraumaSystem _trauma = default!;
    [Dependency] private readonly StatusEffectsSystem _status = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly LanguageSystem _language = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LegionCoreHealComponent, UseInHandEvent>(OnUseInHand);
        SubscribeLocalEvent<LegionCoreHealComponent, AfterInteractEvent>(OnAfterInteract);

        SubscribeLocalEvent<LegionCorruptedComponent, ComponentStartup>(OnCorruptedStartup);
        SubscribeLocalEvent<LegionCorruptedComponent, ComponentShutdown>(OnCorruptedShutdown);
        SubscribeLocalEvent<LegionCorruptedComponent, DetermineEntityLanguagesEvent>(OnDetermineLanguages);
    }

    private void OnCorruptedStartup(Entity<LegionCorruptedComponent> ent, ref ComponentStartup args)
    {
        _language.UpdateEntityLanguages(ent.Owner);
    }

    private void OnCorruptedShutdown(Entity<LegionCorruptedComponent> ent, ref ComponentShutdown args)
    {
        _language.UpdateEntityLanguages(ent.Owner);
    }

    private void OnDetermineLanguages(Entity<LegionCorruptedComponent> ent, ref DetermineEntityLanguagesEvent args)
    {
        if (ent.Comp.LifeStage >= ComponentLifeStage.Stopping)
            return;

        args.UnderstoodLanguages.Clear();
    }

    private void OnUseInHand(Entity<LegionCoreHealComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = TryUse(ent, args.User, args.User);
    }

    private void OnAfterInteract(Entity<LegionCoreHealComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target)
            return;

        args.Handled = TryUse(ent, args.User, target);
    }

    private bool TryUse(Entity<LegionCoreHealComponent> core, EntityUid user, EntityUid target)
    {
        if (!HasComp<DamageableComponent>(target) || !HasComp<MobStateComponent>(target))
            return false;

        var self = user == target;

        if (_mobState.IsDead(target))
        {
            _popup.PopupEntity(Loc.GetString("legion-core-popup-dead"), target, user);
            return true;
        }

        if (HasComp<LegionCoreRegenerationComponent>(target))
        {
            var msg = self
                ? Loc.GetString("legion-core-popup-too-soon-self")
                : Loc.GetString("legion-core-popup-too-soon-other", ("target", target));
            _popup.PopupEntity(msg, target, user);
            return true;
        }

        var now = _timing.CurTime;
        var usage = EnsureComp<LegionCoreUsageComponent>(target);
        usage.Uses.RemoveAll(t => now - t > core.Comp.RepeatWindow);

        var multiplier = usage.Uses.Count > 0 ? core.Comp.RepeatMultiplier : 1f;
        usage.Uses.Add(now);

        var corrupt = usage.Uses.Count > core.Comp.CorruptionThreshold;

        ApplyInstant(core, target, multiplier);
        _audio.PlayPvs(core.Comp.UseSound, target);

        var regen = EnsureComp<LegionCoreRegenerationComponent>(target);
        regen.EndTime = now + core.Comp.Duration;
        regen.TickInterval = core.Comp.TickInterval;
        regen.NextTick = now + core.Comp.TickInterval;
        regen.TickDamageTypes = new List<string>(core.Comp.TickDamageTypes);
        regen.TickHeal = core.Comp.TickHeal * multiplier;
        regen.TickBleedStop = core.Comp.TickBleedStop * multiplier;
        regen.TickBlood = core.Comp.TickBlood * multiplier;
        regen.TickBoneHeal = core.Comp.TickBoneHeal * multiplier;
        regen.TickOrganHeal = core.Comp.TickOrganHeal * multiplier;

        _status.TryAddStatusEffect<IgnoreSlowOnDamageComponent>(target, core.Comp.StatusEffect, core.Comp.Duration, true);

        var fx = Spawn(core.Comp.Effect, Transform(target).Coordinates);
        _transform.SetParent(fx, target);

        if (core.Comp.Whispers.Count > 0)
            _popup.PopupEntity(Loc.GetString(_random.Pick(core.Comp.Whispers)), target, target, PopupType.MediumCaution);

        if (!corrupt && core.Comp.Thoughts.TryGetValue(usage.Uses.Count, out var thought))
            _popup.PopupEntity(Loc.GetString(thought), target, target);

        if (corrupt)
            Corrupt(core, target, now);

        QueueDel(core);
        return true;
    }

    private void ApplyInstant(Entity<LegionCoreHealComponent> core, EntityUid target, float multiplier)
    {
        var spec = new DamageSpecifier();
        var amount = FixedPoint2.New(-core.Comp.InstantHeal * multiplier);
        foreach (var type in _proto.EnumeratePrototypes<DamageTypePrototype>())
        {
            spec.DamageDict[type.ID] = amount;
        }

        _damage.TryChangeDamage(target, spec, true, false,
            targetPart: TargetBodyPart.All,
            splitDamage: SplitDamageBehavior.SplitEnsureAllDamaged);

        _bloodstream.TryModifyBleedAmount(target, -core.Comp.InstantBleedStop * multiplier);
        _bloodstream.TryModifyBloodLevel(target, FixedPoint2.New(core.Comp.InstantBlood * multiplier));

        ClearInfections(target);
    }

    private void ClearInfections(EntityUid target)
    {
        if (!TryComp<BodyComponent>(target, out var body))
            return;

        foreach (var (partUid, _, infection) in _body.GetBodyChildrenWithComponent<SiteInfectionComponent>(target, body).ToList())
        {
            infection.Level = 0f;
            infection.Sanitization = 0f;
            infection.Stage = SiteInfectionStage.Colonized;
            Dirty(partUid, infection);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;
        UpdateCorruption(now, frameTime);

        var query = EntityQueryEnumerator<LegionCoreRegenerationComponent>();
        while (query.MoveNext(out var uid, out var regen))
        {
            if (now < regen.NextTick)
                continue;

            regen.NextTick += regen.TickInterval;
            if (regen.NextTick < now)
                regen.NextTick = now + regen.TickInterval;

            if (_mobState.IsDead(uid))
            {
                RemCompDeferred<LegionCoreRegenerationComponent>(uid);
                continue;
            }

            Tick(uid, regen);

            if (now >= regen.EndTime)
                RemCompDeferred<LegionCoreRegenerationComponent>(uid);
        }
    }

    private void Tick(EntityUid uid, LegionCoreRegenerationComponent regen)
    {
        var spec = new DamageSpecifier();
        var amount = FixedPoint2.New(-regen.TickHeal);
        foreach (var type in regen.TickDamageTypes)
        {
            spec.DamageDict[type] = amount;
        }

        _damage.TryChangeDamage(uid, spec, true, false,
            targetPart: TargetBodyPart.All,
            splitDamage: SplitDamageBehavior.SplitEnsureAllDamaged);

        _bloodstream.TryModifyBleedAmount(uid, -regen.TickBleedStop);
        _bloodstream.TryModifyBloodLevel(uid, FixedPoint2.New(regen.TickBlood));

        HealBonesAndOrgans(uid, regen.TickBoneHeal, regen.TickOrganHeal);
    }

    private void HealBonesAndOrgans(EntityUid uid, float boneHeal, float organHeal)
    {
        if (!TryComp<BodyComponent>(uid, out var body))
            return;

        if (boneHeal > 0f)
        {
            foreach (var (_, _, woundable) in _body.GetBodyChildrenWithComponent<WoundableComponent>(uid, body).ToList())
            {
                var bone = woundable.Bone.ContainedEntities.FirstOrNull();
                if (bone == null || !TryComp<BoneComponent>(bone, out var boneComp))
                    continue;

                _trauma.ApplyDamageToBone(bone.Value, FixedPoint2.New(-boneHeal), boneComp);
            }
        }

        if (organHeal <= 0f)
            return;

        foreach (var (organId, organ) in _body.GetBodyOrgans(uid, body).ToList())
        {
            if (organ.IntegrityModifiers.Count == 0)
                continue;

            var remaining = FixedPoint2.New(organHeal);
            foreach (var (key, value) in organ.IntegrityModifiers.ToArray())
            {
                if (remaining <= FixedPoint2.Zero)
                    break;

                var (identifier, owner) = key;
                if (value <= remaining)
                {
                    remaining -= value;
                    _trauma.TryRemoveOrganDamageModifier(organId, owner, identifier, organ);
                }
                else
                {
                    _trauma.TryChangeOrganDamageModifier(organId, -remaining, owner, identifier, organ);
                    remaining = FixedPoint2.Zero;
                }
            }
        }
    }

    private void Corrupt(Entity<LegionCoreHealComponent> core, EntityUid target, TimeSpan now)
    {
        var already = HasComp<LegionCorruptedComponent>(target);
        var corrupted = EnsureComp<LegionCorruptedComponent>(target);
        corrupted.Mode = core.Comp.CorruptionMode;
        corrupted.EndTime = now + core.Comp.CorruptionDuration;

        var minSleep = (float) core.Comp.SleepCureMin.TotalSeconds;
        var maxSleep = Math.Max(minSleep, (float) core.Comp.SleepCureMax.TotalSeconds);
        corrupted.SleepRequired = TimeSpan.FromSeconds(_random.NextFloat(minSleep, maxSleep));
        corrupted.SleepProgress = TimeSpan.Zero;
        corrupted.Range = core.Comp.CorruptionRange;
        corrupted.Fraction = core.Comp.ReplaceFraction;
        corrupted.MinReplaced = core.Comp.ReplaceMin;
        corrupted.Replaced = new List<EntityUid>();
        corrupted.ReplaceTarget = 0;
        corrupted.NextPick = TimeSpan.Zero;
        Dirty(target, corrupted);

        if (already)
            return;

        _audio.PlayGlobal(core.Comp.CorruptionSound, target);

        if (core.Comp.CorruptionWhispers.Count > 0)
            _popup.PopupEntity(Loc.GetString(_random.Pick(core.Comp.CorruptionWhispers)), target, target, PopupType.LargeCaution);
    }

    private void UpdateCorruption(TimeSpan now, float frameTime)
    {
        var query = EntityQueryEnumerator<LegionCorruptedComponent>();
        while (query.MoveNext(out var uid, out var corrupted))
        {
            if (HasComp<SleepingComponent>(uid))
            {
                corrupted.SleepProgress += TimeSpan.FromSeconds(frameTime);
                if (corrupted.SleepProgress >= corrupted.SleepRequired)
                {
                    RemCompDeferred<LegionCorruptedComponent>(uid);
                    _popup.PopupEntity(Loc.GetString("legion-core-popup-corruption-cured"), uid, uid);
                    continue;
                }
            }

            if (now >= corrupted.EndTime)
            {
                RemCompDeferred<LegionCorruptedComponent>(uid);
                _popup.PopupEntity(Loc.GetString("legion-core-popup-corruption-ended"), uid, uid);
                continue;
            }

            if (corrupted.Mode != LegionHallucinationMode.Self)
                UpdateReplaced(uid, corrupted, now);
        }
    }

    private void UpdateReplaced(EntityUid uid, LegionCorruptedComponent corrupted, TimeSpan now)
    {
        var origin = Transform(uid).Coordinates;
        var rangeSq = corrupted.Range * corrupted.Range;

        var changed = corrupted.Replaced.RemoveAll(e =>
        {
            if (Deleted(e) || _mobState.IsDead(e))
                return true;

            var coords = Transform(e).Coordinates;
            if (!coords.TryDistance(EntityManager, origin, out var dist))
                return true;

            return dist * dist > rangeSq;
        }) > 0;

        var needMore = corrupted.ReplaceTarget == 0 || corrupted.Replaced.Count < corrupted.ReplaceTarget;
        if (needMore && now >= corrupted.NextPick)
        {
            corrupted.NextPick = now + TimeSpan.FromSeconds(1);

            var candidates = new List<EntityUid>();
            foreach (var mob in _lookup.GetEntitiesInRange<MobStateComponent>(origin, corrupted.Range))
            {
                if (mob.Owner == uid || _mobState.IsDead(mob.Owner) || corrupted.Replaced.Contains(mob.Owner))
                    continue;

                if (!Transform(mob.Owner).Coordinates.TryDistance(EntityManager, origin, out var dist)
                    || dist * dist > rangeSq)
                    continue;

                candidates.Add(mob.Owner);
            }

            if (corrupted.ReplaceTarget == 0 && candidates.Count > 0)
            {
                var share = (int) Math.Floor(candidates.Count * corrupted.Fraction);
                corrupted.ReplaceTarget = Math.Max(share, corrupted.MinReplaced);
            }

            while (corrupted.Replaced.Count < corrupted.ReplaceTarget && candidates.Count > 0)
            {
                corrupted.Replaced.Add(_random.PickAndTake(candidates));
                changed = true;
            }
        }

        if (changed)
            Dirty(uid, corrupted);
    }
}