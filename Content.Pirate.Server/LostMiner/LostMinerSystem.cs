// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Pirate.Shared.LostMiner;
using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Ensnaring.Components;
using Content.Shared.FixedPoint;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC.Systems;
using Content.Shared.Popups;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.LostMiner;

public sealed class LostMinerSystem : EntitySystem
{
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly HTNSystem _htn = default!;
    [Dependency] private readonly IComponentFactory _compFactory = default!;
    [Dependency] private readonly NpcFactionSystem _npcFaction = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly ItemSlotsSystem _itemSlots = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _movementSpeed = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LostMinerComponent, MeleeHitEvent>(OnMeleeHit);
        SubscribeLocalEvent<LostMinerMarkerProjectileComponent, ProjectileHitEvent>(OnMarkerHit);

        SubscribeLocalEvent<MetaDataComponent, ProjectileHitEvent>(OnAnyProjectileHit);
        SubscribeLocalEvent<MetaDataComponent, MeleeHitEvent>(OnAnyMeleeHit);

        SubscribeLocalEvent<LostMinerComponent, DamageChangedEvent>(OnDamageChanged);

        SubscribeLocalEvent<LostMinerComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;

        var marked = EntityQueryEnumerator<LostMinerMarkedComponent>();
        while (marked.MoveNext(out var markedUid, out var mark))
        {
            if (curTime >= mark.ExpireAt)
                RemCompDeferred<LostMinerMarkedComponent>(markedUid);
        }

        var general = EntityQueryEnumerator<LostMinerComponent>();
        while (general.MoveNext(out var gUid, out var gMiner))
        {
            if (!gMiner.Stripped)
            {
                gMiner.Stripped = true;
                StripComponents(gUid, gMiner);
            }

            if (!_mobState.IsDead(gUid))
            {
                Regenerate(gUid, gMiner, curTime);
                continue;
            }

            if (!gMiner.Dropped)
            {
                gMiner.Dropped = true;
                gMiner.BolaPending = false;
                gMiner.RepeaterActive = false;
                gMiner.DustAt = curTime + TimeSpan.FromSeconds(gMiner.DustDelay);
                DropLoot(gUid, gMiner);
            }
            else if (curTime >= gMiner.DustAt)
            {
                TurnToDust(gUid, gMiner);
            }
        }

        var bolas = EntityQueryEnumerator<LostMinerBolaComponent>();
        while (bolas.MoveNext(out var bolaUid, out var bola))
        {
            var lifetime = TimeSpan.FromSeconds(bola.Lifetime);

            if (bola.DecayAt == TimeSpan.Zero)
                bola.DecayAt = curTime + lifetime;

            if (TryComp<EnsnaringComponent>(bolaUid, out var ensnaring) && ensnaring.Ensnared != null)
            {
                bola.WasEnsnaring = true;
                bola.DecayAt = curTime + lifetime;
                continue;
            }

            if (bola.WasEnsnaring)
            {
                DecayBola(bolaUid, bola);
                continue;
            }

            if (_container.IsEntityInContainer(bolaUid))
            {
                bola.DecayAt = curTime + lifetime;
                continue;
            }

            if (curTime >= bola.DecayAt)
                DecayBola(bolaUid, bola);
        }

        var query = EntityQueryEnumerator<LostMinerComponent, HTNComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var miner, out var htn, out var xform))
        {
            if (miner.BurstActive && curTime >= miner.BurstEnd)
            {
                miner.BurstActive = false;
                _movementSpeed.RefreshMovementSpeedModifiers(uid);
            }

            if (_mobState.IsIncapacitated(uid))
            {
                miner.BolaPending = false;
                miner.RepeaterActive = false;
                continue;
            }

            if (miner.Pose == LostMinerPose.OneHand && !miner.BolaPending && curTime >= miner.PoseResetAt)
                SetPose(uid, miner, LostMinerPose.TwoHand);

            if (miner.BolaPending && curTime >= miner.BolaWindupEnd)
                FinishBolaThrow(uid, miner, xform, curTime);

            if (miner.RepeaterActive)
                UpdateRepeater(uid, miner, xform, curTime);

            if (miner.NextBola == TimeSpan.Zero)
            {
                miner.NextBola = curTime + RandomBolaDelay(miner);
                miner.NextMarker = curTime + TimeSpan.FromSeconds(1.5);
                miner.NextRepeater = curTime + TimeSpan.FromSeconds(2);
                miner.NextAction = curTime;
            }

            PickTarget(uid, miner, htn, curTime);

            if (!htn.Blackboard.TryGetValue<EntityUid>("Target", out var target, EntityManager))
                continue;

            if (!Exists(target) || _mobState.IsIncapacitated(target))
                continue;

            var targetXform = Transform(target);
            if (targetXform.MapID != xform.MapID)
                continue;

            if (miner.Stage < 0 && miner.Stages.Count > 0)
            {
                miner.Stage = 0;
                Shout(uid, miner, miner.Stages[0].Shouts, PopupType.LargeCaution, force: true);
                _movementSpeed.RefreshMovementSpeedModifiers(uid);
            }

            var delta = _transform.GetWorldPosition(targetXform) - _transform.GetWorldPosition(xform);
            var distance = delta.Length();

            TrackChase(miner, target, distance, curTime);

            if (curTime < miner.NextAction)
                continue;

            if (TryStartBola(uid, miner, target, distance, curTime))
                continue;

            if (TryStartRepeater(uid, miner, target, distance, curTime))
                continue;

            TryShootMarker(uid, miner, target, delta, distance, curTime);
        }
    }

    private void StripComponents(EntityUid uid, LostMinerComponent miner)
    {
        foreach (var name in miner.StripComponents)
        {
            if (_compFactory.TryGetRegistration(name, out var registration))
                RemComp(uid, registration.Type);
            else
                Log.Warning($"LostMiner: компонента '{name}' не існує, пропускаю.");
        }
    }

    private void DropLoot(EntityUid uid, LostMinerComponent miner)
    {
        var center = _transform.GetMapCoordinates(uid);

        foreach (var drop in miner.DeathDrops)
        {
            if (!_proto.HasIndex<EntityPrototype>(drop.Id.Id))
            {
                Log.Error($"LostMiner: прототип здобичі '{drop.Id.Id}' не знайдено, пропускаю.");
                continue;
            }

            var offset = new Vector2(_random.NextFloat(-0.5f, 0.5f), _random.NextFloat(-0.5f, 0.5f));
            var item = Spawn(drop.Id.Id, center.Offset(offset));

            var upgrades = new List<LostMinerUpgradeDrop>(drop.Upgrades);

            foreach (var choice in drop.UpgradeChoices)
            {
                if (PickUpgradeOption(choice) is { } picked)
                    upgrades.Add(new LostMinerUpgradeDrop { Id = picked });
            }

            if (upgrades.Count > 0)
                InstallUpgrades(item, upgrades);
        }
    }

    private EntProtoId? PickUpgradeOption(LostMinerUpgradeChoice choice)
    {
        var total = choice.NoneWeight;
        foreach (var option in choice.Options)
            total += option.Weight;

        if (total <= 0f)
            return null;

        var roll = _random.NextFloat(0f, total);

        foreach (var option in choice.Options)
        {
            if (roll < option.Weight)
                return option.Id;

            roll -= option.Weight;
        }

        return null;
    }

    private void InstallUpgrades(EntityUid weapon, List<LostMinerUpgradeDrop> upgrades)
    {
        if (!TryComp<ItemSlotsComponent>(weapon, out var slots))
        {
            Log.Warning($"LostMiner: у {ToPrettyString(weapon)} немає слотів, модулі не вставлено.");
            return;
        }

        foreach (var upgrade in upgrades)
        {
            if (!_random.Prob(upgrade.Chance))
            {
                DropUpgradeRemains(weapon, upgrade);
                continue;
            }

            if (!_proto.HasIndex<EntityPrototype>(upgrade.Id.Id))
            {
                Log.Error($"LostMiner: модуль '{upgrade.Id.Id}' не знайдено, пропускаю.");
                continue;
            }

            var module = Spawn(upgrade.Id.Id, Transform(weapon).Coordinates);
            var inserted = false;

            foreach (var slot in slots.Slots.Values)
            {
                if (slot.HasItem)
                    continue;

                if (_itemSlots.TryInsert(weapon, slot, module, null))
                {
                    inserted = true;
                    break;
                }
            }

            if (!inserted)
                Log.Warning($"LostMiner: модуль '{upgrade.Id.Id}' не підійшов до жодного слота {ToPrettyString(weapon)}, лежить поруч.");
        }
    }

    private void DropUpgradeRemains(EntityUid weapon, LostMinerUpgradeDrop upgrade)
    {
        var coords = _transform.GetMapCoordinates(weapon);

        foreach (var proto in upgrade.FailDrops)
        {
            if (!_proto.HasIndex<EntityPrototype>(proto.Id))
            {
                Log.Error($"LostMiner: прототип '{proto.Id}' не знайдено, пропускаю.");
                continue;
            }

            var offset = new Vector2(_random.NextFloat(-0.4f, 0.4f), _random.NextFloat(-0.4f, 0.4f));
            Spawn(proto.Id, coords.Offset(offset));
        }

        if (upgrade.FailEffect is not { } effect)
            return;

        if (_proto.HasIndex<EntityPrototype>(effect.Id))
            Spawn(effect.Id, coords);
        else
            Log.Error($"LostMiner: ефект '{effect.Id}' не знайдено.");
    }

    private void TurnToDust(EntityUid uid, LostMinerComponent miner)
    {
        if (_proto.HasIndex<EntityPrototype>(miner.DustProto.Id))
            Spawn(miner.DustProto.Id, _transform.GetMapCoordinates(uid));

        QueueDel(uid);
    }

    private void DecayBola(EntityUid uid, LostMinerBolaComponent bola)
    {
        var coords = _transform.GetMapCoordinates(uid);

        foreach (var proto in bola.DecayDrops)
        {
            if (!_proto.HasIndex<EntityPrototype>(proto.Id))
            {
                Log.Error($"LostMiner: прототип '{proto.Id}' для розпаду болі не знайдено.");
                continue;
            }

            Spawn(proto.Id, coords);
        }

        QueueDel(uid);
    }

    private bool TryStartBola(EntityUid uid, LostMinerComponent miner, EntityUid target, float distance, TimeSpan curTime)
    {
        if (miner.BolaPending
            || miner.RepeaterActive
            || curTime < miner.NextBola
            || distance < miner.BolaMinRange
            || distance > miner.BolaMaxRange)
            return false;

        miner.NextBola = curTime + RandomBolaDelay(miner);

        if (TryComp<EnsnareableComponent>(target, out var ensnareable) && ensnareable.IsEnsnared)
            return false;

        var windup = TimeSpan.FromSeconds(miner.BolaWindup);

        miner.BolaPending = true;
        miner.BolaTarget = target;
        miner.BolaWindupEnd = curTime + windup;
        miner.NextAction = curTime + windup + miner.GlobalActionDelay;

        SetPose(uid, miner, LostMinerPose.OneHand);
        return true;
    }

    private void FinishBolaThrow(EntityUid uid, LostMinerComponent miner, TransformComponent xform, TimeSpan curTime)
    {
        miner.BolaPending = false;
        miner.PoseResetAt = curTime + TimeSpan.FromSeconds(miner.PoseResetDelay);

        var target = miner.BolaTarget;

        if (!Exists(target) || _mobState.IsIncapacitated(target))
            return;

        var targetXform = Transform(target);
        if (targetXform.MapID != xform.MapID)
            return;

        var delta = _transform.GetWorldPosition(targetXform) - _transform.GetWorldPosition(xform);
        var distance = delta.Length();

        if (distance < 0.5f || distance > miner.BolaMaxRange + 2f)
            return;

        var direction = Vector2.Normalize(delta);

        var spawnPos = _transform.GetMapCoordinates(uid).Offset(direction * miner.BolaSpawnOffset);
        var bola = Spawn(miner.BolaProto, spawnPos);

        _throwing.TryThrow(
            bola,
            delta - direction * miner.BolaSpawnOffset,
            baseThrowSpeed: miner.BolaSpeed,
            recoil: false,
            playSound: false,
            doSpin: true,
            predicted: false);

        PlaySafe(miner.BolaSound, uid);
    }

    private TimeSpan RandomBolaDelay(LostMinerComponent miner)
    {
        return TimeSpan.FromSeconds(_random.NextFloat(miner.BolaCooldownMin, miner.BolaCooldownMax));
    }

    private bool TryStartRepeater(EntityUid uid, LostMinerComponent miner, EntityUid target, float distance, TimeSpan curTime)
    {
        if (miner.RepeaterActive
            || miner.BolaPending
            || miner.RepeaterBurst <= 0
            || curTime < miner.NextRepeater
            || distance < miner.RepeaterMinRange
            || distance > miner.RepeaterMaxRange
            || curTime - miner.ChaseSince < TimeSpan.FromSeconds(miner.ChaseThreshold))
            return false;

        miner.ChaseSince = curTime;
        miner.ChaseThreshold = _random.NextFloat(miner.ChaseFailMin, miner.ChaseFailMax);

        var sequence = TimeSpan.FromSeconds(
            miner.RepeaterDrawTime
            + miner.RepeaterBurst * miner.RepeaterShotInterval
            + miner.RepeaterHolsterDelay);

        miner.RepeaterActive = true;
        miner.RepeaterTarget = target;
        miner.RepeaterShotsLeft = miner.RepeaterBurst;
        miner.RepeaterNextShot = curTime + TimeSpan.FromSeconds(miner.RepeaterDrawTime);
        miner.NextRepeater = curTime + sequence + miner.RepeaterCooldown;
        miner.NextAction = curTime + sequence + miner.GlobalActionDelay;

        SetPose(uid, miner, LostMinerPose.Repeater);
        return true;
    }

    private void UpdateRepeater(EntityUid uid, LostMinerComponent miner, TransformComponent xform, TimeSpan curTime)
    {
        if (curTime < miner.RepeaterNextShot)
            return;

        if (miner.RepeaterShotsLeft > 0)
        {
            var target = miner.RepeaterTarget;

            if (Exists(target)
                && !_mobState.IsIncapacitated(target)
                && Transform(target).MapID == xform.MapID)
            {
                var delta = _transform.GetWorldPosition(Transform(target)) - _transform.GetWorldPosition(xform);

                if (delta.LengthSquared() > 0.01f)
                {
                    FireProjectile(uid, miner.RepeaterProjectile, Vector2.Normalize(delta), miner.RepeaterSpeed, miner.RepeaterSound, miner.RepeaterSpread);

                    miner.RepeaterShotsLeft--;
                    miner.RepeaterNextShot = curTime + TimeSpan.FromSeconds(
                        miner.RepeaterShotsLeft > 0 ? miner.RepeaterShotInterval : miner.RepeaterHolsterDelay);
                    return;
                }
            }

            miner.RepeaterShotsLeft = 0;
        }

        miner.RepeaterActive = false;
        SetPose(uid, miner, LostMinerPose.TwoHand);
    }

    private void TryShootMarker(EntityUid uid, LostMinerComponent miner, EntityUid target, Vector2 delta, float distance, TimeSpan curTime)
    {
        if (miner.RepeaterActive
            || miner.BolaPending
            || curTime < miner.NextMarker
            || distance < miner.MarkerMinRange
            || distance > miner.MarkerMaxRange)
            return;

        if (HasComp<LostMinerMarkedComponent>(target))
            return;

        miner.NextMarker = curTime + miner.MarkerCooldown;
        miner.NextAction = curTime + miner.GlobalActionDelay;

        FireProjectile(uid, miner.MarkerProjectile, Vector2.Normalize(delta), miner.MarkerSpeed, miner.MarkerSound);
    }

    private void PickTarget(EntityUid uid, LostMinerComponent miner, HTNComponent htn, TimeSpan curTime)
    {
        if (curTime < miner.NextTargetPick)
            return;

        miner.NextTargetPick = curTime + TimeSpan.FromSeconds(miner.TargetPickInterval);

        var desired = EntityUid.Invalid;
        var attacker = miner.LastAttacker;

        if (attacker != EntityUid.Invalid
            && curTime - miner.LastAttackerAt <= TimeSpan.FromSeconds(miner.AttackerMemory)
            && IsValidTarget(uid, attacker, miner.TargetRadius * 1.5f))
        {
            desired = attacker;
            _npcFaction.AggroEntity(uid, attacker);
        }
        else
        {
            var current = miner.PreferredTarget;

            if (current != EntityUid.Invalid
                && IsPlayer(current)
                && IsValidTarget(uid, current, miner.TargetRadius + 5f))
                desired = current;
            else
                desired = FindNearestPlayer(uid, miner.TargetRadius);
        }

        miner.PreferredTarget = desired;

        if (desired == EntityUid.Invalid)
            htn.Blackboard.Remove<EntityUid>(NPCBlackboard.CurrentOrderedTarget);
        else
            htn.Blackboard.SetValue(NPCBlackboard.CurrentOrderedTarget, desired);

        if (htn.Blackboard.TryGetValue<EntityUid>("Target", out var currentTarget, EntityManager)
            && currentTarget != desired)
        {
            if (htn.Plan != null)
            {
                _htn.ShutdownTask(htn.Plan.CurrentOperator, htn.Blackboard, HTNOperatorStatus.BetterPlan);
                _htn.ShutdownPlan(htn);
            }

            _htn.Replan(htn);
        }
    }

    private bool IsPlayer(EntityUid target)
    {
        return HasComp<ActorComponent>(target)
               || (TryComp<MindContainerComponent>(target, out var mind) && mind.HasMind);
    }

    private bool IsValidTarget(EntityUid owner, EntityUid target, float range)
    {
        if (!Exists(target) || !HasComp<MobStateComponent>(target) || !_mobState.IsAlive(target))
            return false;

        var ownerXform = Transform(owner);
        var targetXform = Transform(target);

        if (targetXform.MapID != ownerXform.MapID)
            return false;

        return (_transform.GetWorldPosition(targetXform) - _transform.GetWorldPosition(ownerXform)).Length() <= range;
    }

    private EntityUid FindNearestPlayer(EntityUid owner, float radius)
    {
        var best = EntityUid.Invalid;
        var bestDistance = float.MaxValue;
        var ownerPos = _transform.GetWorldPosition(Transform(owner));

        foreach (var candidate in _npcFaction.GetNearbyHostiles(owner, radius))
        {
            if (!IsPlayer(candidate) || !IsValidTarget(owner, candidate, radius))
                continue;

            var distance = (_transform.GetWorldPosition(Transform(candidate)) - ownerPos).Length();
            if (distance >= bestDistance)
                continue;

            best = candidate;
            bestDistance = distance;
        }

        return best;
    }

    private void TrackChase(LostMinerComponent miner, EntityUid target, float distance, TimeSpan curTime)
    {
        if (miner.ChaseTarget == target && distance > miner.ChaseCloseRange)
            return;

        miner.ChaseTarget = target;
        miner.ChaseSince = curTime;
        miner.ChaseThreshold = _random.NextFloat(miner.ChaseFailMin, miner.ChaseFailMax);
    }

    private void FireProjectile(EntityUid uid, EntProtoId proto, Vector2 direction, float speed, SoundSpecifier? sound, float spreadDegrees = 0f)
    {
        if (spreadDegrees > 0f)
        {
            var rad = MathF.PI / 180f * _random.NextFloat(-spreadDegrees, spreadDegrees);
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            direction = new Vector2(direction.X * cos - direction.Y * sin, direction.X * sin + direction.Y * cos);
        }

        var projectile = Spawn(proto, Transform(uid).Coordinates);

        if (TryComp<ProjectileComponent>(projectile, out var projComp))
        {
            projComp.Shooter = uid;
            projComp.Weapon = uid;
            Dirty(projectile, projComp);
        }

        _physics.SetLinearVelocity(projectile, direction * speed);
        _transform.SetWorldRotation(projectile, direction.ToWorldAngle());

        PlaySafe(sound, uid);
    }

    private void OnMarkerHit(EntityUid uid, LostMinerMarkerProjectileComponent marker, ref ProjectileHitEvent args)
    {
        var target = args.Target;

        if (!HasComp<MobStateComponent>(target)
            || args.Shooter == target
            || !_mobState.IsAlive(target))
            return;

        var mark = EnsureComp<LostMinerMarkedComponent>(target);
        mark.ExpireAt = _timing.CurTime + TimeSpan.FromSeconds(marker.Duration);
        mark.BonusDamage = new(marker.BonusDamage);
    }

    private void OnAnyProjectileHit(EntityUid uid, MetaDataComponent comp, ref ProjectileHitEvent args)
    {
        if (!TryComp<LostMinerComponent>(args.Target, out var miner)
            || MathF.Abs(miner.RangedTakenMultiplier - 1f) < 0.001f)
            return;

        foreach (var type in new List<string>(args.Damage.DamageDict.Keys))
            args.Damage.DamageDict[type] *= miner.RangedTakenMultiplier;
    }

    private void OnAnyMeleeHit(EntityUid uid, MetaDataComponent comp, MeleeHitEvent args)
    {
        if (!args.IsHit || args.Handled)
            return;

        if (args.Weapon.IsValid() && uid != args.Weapon)
            return;

        foreach (var hit in args.HitEntities)
        {
            if (!TryComp<LostMinerComponent>(hit, out var miner))
                continue;

            var extra = miner.MeleeTakenMultiplier - 1f;
            if (extra < 0.001f)
                continue;

            _damageable.TryChangeDamage(hit, (args.BaseDamage + args.BonusDamage) * extra);
        }
    }

    private void OnMeleeHit(EntityUid uid, LostMinerComponent miner, MeleeHitEvent args)
    {
        if (!args.IsHit || args.HitEntities.Count == 0)
            return;

        foreach (var hit in args.HitEntities)
        {
            if (!TryComp<LostMinerMarkedComponent>(hit, out var mark))
                continue;

            args.BonusDamage += mark.BonusDamage;
            RemCompDeferred<LostMinerMarkedComponent>(hit);
        }
    }

    private void OnDamageChanged(EntityUid uid, LostMinerComponent miner, ref DamageChangedEvent args)
    {
        if (_mobState.IsDead(uid))
            return;

        var refresh = false;

        if (args.DamageIncreased
            && args.Origin is { } attacker
            && attacker != uid
            && HasComp<MobStateComponent>(attacker))
        {
            miner.LastAttacker = attacker;
            miner.LastAttackerAt = _timing.CurTime;
        }

        var total = args.Damageable.TotalDamage.Float();
        var next = miner.Stage + 1;
        var stageChanged = false;

        while (next < miner.Stages.Count && total >= miner.Stages[next].Damage)
        {
            miner.Stage = next;
            stageChanged = true;
            next++;
        }

        if (stageChanged)
        {
            Shout(uid, miner, miner.Stages[miner.Stage].Shouts, PopupType.LargeCaution, force: true);
            refresh = true;
        }

        if (args.DamageDelta != null)
        {
            var tookDamage = false;
            foreach (var (type, value) in args.DamageDelta.DamageDict)
            {
                if (value <= FixedPoint2.Zero)
                    continue;

                tookDamage = true;
                miner.DamageTaken.DamageDict.TryGetValue(type, out var current);
                miner.DamageTaken.DamageDict[type] = current + value;
            }

            if (tookDamage)
                miner.LastDamageAt = _timing.CurTime;

            var amount = args.DamageDelta.GetTotal().Float();

            if (amount > 0f)
            {
                if (miner.BurstNeeded <= 0f)
                    miner.BurstNeeded = RandomBurstThreshold(miner);

                miner.BurstAccum += amount;

                if (miner.BurstAccum >= miner.BurstNeeded)
                {
                    miner.BurstAccum = 0f;
                    miner.BurstNeeded = RandomBurstThreshold(miner);
                    miner.BurstActive = true;
                    miner.BurstEnd = _timing.CurTime + TimeSpan.FromSeconds(miner.BurstDuration);

                    if (!stageChanged && miner.BurstShouts.Count > 0)
                        Shout(uid, miner, miner.BurstShouts, PopupType.MediumCaution);

                    refresh = true;
                }
            }
        }

        if (refresh)
            _movementSpeed.RefreshMovementSpeedModifiers(uid);
    }

    private float RandomBurstThreshold(LostMinerComponent miner)
    {
        return _random.NextFloat(miner.BurstDamageMin, miner.BurstDamageMax);
    }

    private void OnRefreshSpeed(EntityUid uid, LostMinerComponent miner, RefreshMovementSpeedModifiersEvent args)
    {
        var mult = 1f;

        if (miner.Stage >= 0 && miner.Stage < miner.Stages.Count)
            mult *= miner.Stages[miner.Stage].SpeedMultiplier;

        if (miner.BurstActive)
            mult *= miner.BurstSpeedMultiplier;

        if (MathF.Abs(mult - 1f) > 0.001f)
            args.ModifySpeed(mult, mult);
    }

    private void SetPose(EntityUid uid, LostMinerComponent miner, LostMinerPose pose)
    {
        miner.Pose = pose;
        _appearance.SetData(uid, LostMinerVisuals.Pose, pose);
    }

    private void PlayLaugh(EntityUid uid, LostMinerComponent miner)
    {
        if (miner.Stage >= miner.RageLaughStage && miner.RageLaughSounds.Count > 0)
        {
            foreach (var sound in miner.RageLaughSounds)
                PlaySafe(sound, uid);

            return;
        }

        PlaySafe(miner.LaughSound, uid);
    }

    private void PlaySafe(SoundSpecifier? sound, EntityUid uid)
    {
        if (sound == null)
            return;

        try
        {
            _audio.PlayPvs(sound, uid);
        }
        catch (Exception e)
        {
            Log.Error($"LostMiner: не вдалося відтворити звук: {e.Message}");
        }
    }

    private void Shout(EntityUid uid, LostMinerComponent miner, List<string> locIds, PopupType type, bool force = false)
    {
        if (locIds.Count == 0)
            return;

        var curTime = _timing.CurTime;
        if (!force && curTime < miner.NextShoutAt)
            return;

        miner.NextShoutAt = curTime + TimeSpan.FromSeconds(_random.NextFloat(miner.ShoutCooldownMin, miner.ShoutCooldownMax));

        var id = locIds[0];

        if (locIds.Count > 1)
        {
            for (var i = 0; i < 8; i++)
            {
                id = _random.Pick(locIds);

                if (id != miner.LastShout)
                    break;
            }
        }

        miner.LastShout = id;
        _popup.PopupEntity(Loc.GetString(id), uid, type);

        PlayLaugh(uid, miner);
    }

    private void Regenerate(EntityUid uid, LostMinerComponent miner, TimeSpan curTime)
    {
        if (miner.RegenPerSecond <= 0f || curTime < miner.NextRegen)
            return;

        miner.NextRegen = curTime + TimeSpan.FromSeconds(miner.RegenInterval);

        if (curTime < miner.LastDamageAt + TimeSpan.FromSeconds(miner.RegenDelay)
            || miner.DamageTaken.DamageDict.Count == 0)
            return;

        var budget = FixedPoint2.New(miner.RegenPerSecond * miner.RegenInterval);
        var heal = new DamageSpecifier();

        foreach (var type in new List<string>(miner.DamageTaken.DamageDict.Keys))
        {
            if (budget <= FixedPoint2.Zero)
                break;

            var owed = miner.DamageTaken.DamageDict[type];
            var take = FixedPoint2.Min(owed, budget);

            heal.DamageDict[type] = -take;
            budget -= take;

            var left = owed - take;
            if (left <= FixedPoint2.Zero)
                miner.DamageTaken.DamageDict.Remove(type);
            else
                miner.DamageTaken.DamageDict[type] = left;
        }

        if (heal.DamageDict.Count == 0)
            return;

        _damageable.TryChangeDamage(uid, heal, true);
    }
}