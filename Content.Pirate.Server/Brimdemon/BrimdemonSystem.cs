using System.Linq;
using System.Numerics;
using Content.Pirate.Shared.Brimdemon;
using Content.Server.NPC.HTN;
using Content.Server.NPC.Systems;
using Content.Shared.CombatMode;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Mining.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Melee.Events;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.Brimdemon;

public sealed partial class BrimdemonSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly SharedCombatModeSystem _combat = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;
    [Dependency] private readonly NPCSteeringSystem _steering = default!;
    [Dependency] private readonly SharedPointLightSystem _light = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;

    private readonly HashSet<Entity<MobStateComponent>> _mobs = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BrimdemonComponent, AttackedEvent>(OnAttacked);
        SubscribeLocalEvent<BrimdemonComponent, MobStateChangedEvent>(OnMobState);
        SubscribeLocalEvent<BrimdemonComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BrimdemonComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
    }

    public HTNOperatorStatus Hunt(EntityUid uid, EntityUid target)
    {
        if (!TryComp<BrimdemonComponent>(uid, out var comp))
            return HTNOperatorStatus.Failed;

        if (TerminatingOrDeleted(target))
            return HTNOperatorStatus.Failed;

        if (TryComp<MobStateComponent>(target, out var state) && state.CurrentState == MobState.Dead)
            return HTNOperatorStatus.Finished;

        if (_mobState.IsIncapacitated(target))
            return HTNOperatorStatus.Failed;

        if (comp.Charging || comp.ScreamPending)
            return HTNOperatorStatus.Continuing;

        var xform = Transform(uid);
        var targetXform = Transform(target);

        if (xform.MapID != targetXform.MapID)
            return HTNOperatorStatus.Failed;

        var own = _transform.GetWorldPosition(uid);
        var offset = _transform.GetWorldPosition(target) - own;
        var range = offset.Length();
        if (range > 20f)
            return HTNOperatorStatus.Failed;

        var clear = range > 0.01f
            && ClearDistance(xform.MapID, own, offset / range, range) >= range - 0.5f;

        if (!comp.Firing)
        {
            if (range <= comp.ScreamTriggerRange && _timing.CurTime >= comp.NextScream)
            {
                StartScream((uid, comp), offset);
                return HTNOperatorStatus.Continuing;
            }

            var biting = false;
            if (_melee.TryGetWeapon(uid, out var weaponUid, out var weapon)
                && range <= weapon.Range)
            {
                biting = true;
                _combat.SetInCombatMode(uid, true);
                _melee.AttemptLightAttack(uid, weaponUid, weapon, target);
            }

            if (!biting && clear && range <= comp.FireDistance && _timing.CurTime >= comp.NextBeam)
            {
                StartCharge((uid, comp), xform.MapID, own, offset.ToWorldAngle(), target, range);
                return HTNOperatorStatus.Continuing;
            }
        }

        EntityCoordinates destination;
        if (!clear || range > comp.PreferredDistance)
        {
            destination = new EntityCoordinates(target, Vector2.Zero);
        }
        else
        {
            Vector2 goal;
            if (range < comp.MinDistance && range > 0.01f)
                goal = own - offset / range * 2f;
            else
            {
                if (_timing.CurTime >= comp.NextStrafeFlip)
                {
                    comp.StrafeSign = _random.Prob(0.5f) ? 1f : -1f;
                    comp.NextStrafeFlip = _timing.CurTime
                        + TimeSpan.FromSeconds(_random.NextFloat(comp.StrafeFlipMin, comp.StrafeFlipMax));
                }

                var radial = offset / range;
                var side = new Vector2(-radial.Y, radial.X) * comp.StrafeSign;
                var desired = (comp.MinDistance + comp.PreferredDistance) / 2f;
                goal = own + side * comp.StrafeStep + radial * (range - desired) * 0.5f;
            }

            destination = _transform.ToCoordinates(xform.ParentUid, new MapCoordinates(goal, xform.MapID));
        }

        var steering = _steering.Register(uid, destination);
        steering.Range = 0.15f;

        if (steering.Status == SteeringStatus.NoPath)
        {
            StopHunt(uid);
            return HTNOperatorStatus.Failed;
        }

        return HTNOperatorStatus.Continuing;
    }

    public void StopHunt(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid))
            return;

        _steering.Unregister(uid);
        _combat.SetInCombatMode(uid, false);
    }

    private EntityUid? FindBlocker(MapId map, Vector2 position)
    {
        var coords = new MapCoordinates(position, map);
        if (!_map.TryFindGridAt(coords, out var gridUid, out var grid))
            return null;

        foreach (var ent in _map.GetAnchoredEntities(gridUid, grid, _map.TileIndicesFor(gridUid, grid, coords)))
        {
            if (TryComp<OccluderComponent>(ent, out var occluder) && occluder.Enabled)
                return ent;
        }

        return null;
    }

    private float ClearDistance(MapId map, Vector2 origin, Vector2 dir, float max)
    {
        return ClearDistance(map, origin, dir, max, out _);
    }

    private float ClearDistance(MapId map, Vector2 origin, Vector2 dir, float max, out EntityUid? blocker)
    {
        const float step = 0.2f;
        blocker = null;
        for (var d = step; d <= max; d += step)
        {
            var hit = FindBlocker(map, origin + dir * d);
            if (hit != null)
            {
                blocker = hit;
                return d - step;
            }
        }

        return max;
    }

    private bool IsBreakable(BrimdemonComponent comp, EntityUid uid)
    {
        if (MetaData(uid).EntityPrototype?.ID is not { } id)
            return false;

        foreach (var prefix in comp.BreakableProtos)
        {
            if (id.StartsWith(prefix, StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    private void StartCharge(Entity<BrimdemonComponent> ent, MapId map, Vector2 origin, Angle aim, EntityUid target, float range)
    {
        var comp = ent.Comp;
        _steering.Unregister(ent.Owner);
        comp.Charging = true;
        comp.Aim = aim;
        comp.Target = target;
        comp.Map = map;
        comp.Origin = origin;
        aim = (AimPoint(target, comp.AimLead) - origin).ToWorldAngle();
        comp.Aim = aim;

        comp.SecondPhase = TryComp<DamageableComponent>(ent.Owner, out var damageable)
            && damageable.TotalDamage.Float() >= comp.SecondPhaseDamage;

        var power = Math.Clamp((range + 1f - comp.BeamRange) / (comp.MaxBeamRange - comp.BeamRange), 0f, 1f);
        comp.ChargeDuration = comp.ChargeTime;
        comp.Range = comp.BeamRange + (comp.MaxBeamRange - comp.BeamRange) * power;
        comp.TurnScale = 1f + (comp.TurnScaleAtMax - 1f) * power;
        comp.ChargeStart = _timing.CurTime;
        comp.AimVelocity = 0f;
        comp.BeamDuration = _random.NextFloat(comp.BeamTimeMin, comp.BeamTimeMax);
        comp.PhaseEnd = _timing.CurTime + TimeSpan.FromSeconds(comp.ChargeDuration);

        comp.Beams.Clear();
        comp.Beams.Add(new BrimdemonBeam());

        comp.Facing = SnapCardinal(aim);
        _transform.SetWorldRotation(ent.Owner, comp.Facing);
        _appearance.SetData(ent.Owner, BrimdemonVisuals.State, BrimdemonVisualState.Charging);

        var best = comp.ChargeSounds[0];
        foreach (var sound in comp.ChargeSounds)
        {
            if (MathF.Abs(sound.Length - comp.ChargeDuration) < MathF.Abs(best.Length - comp.ChargeDuration))
                best = sound;
        }

        var pitch = Math.Clamp(best.Length / comp.ChargeDuration, 0.75f, 1.35f);
        comp.ChargeStream = _audio.PlayPvs(best.Sound, ent.Owner, AudioParams.Default.WithPitchScale(pitch))?.Entity;

        _popup.PopupEntity(Loc.GetString("brimdemon-target-warning"), target, target, PopupType.MediumCaution);
    }

    private void Fire(Entity<BrimdemonComponent> ent)
    {
        var comp = ent.Comp;
        comp.Charging = false;
        comp.FireAim = comp.Aim;
        UpdateBeam(comp);

        if (comp.Beams.All(beam => beam.Length == 0))
        {
            var emote = _random.Pick(new[] { "brimdemon-fail-cough", "brimdemon-fail-wheeze", "brimdemon-fail-smoke" });
            _popup.PopupEntity(Loc.GetString(emote), ent.Owner);
            EndBeam(ent);
            return;
        }

        comp.Firing = true;
        EnsureComp<NoRotateOnMoveComponent>(ent.Owner);
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
        comp.PhaseEnd = _timing.CurTime + TimeSpan.FromSeconds(comp.BeamDuration);
        comp.NextTick = _timing.CurTime + TimeSpan.FromSeconds(comp.TickInterval);
        _appearance.SetData(ent.Owner, BrimdemonVisuals.State, BrimdemonVisualState.Firing);
        _light.SetEnergy(ent.Owner, comp.PeakLightEnergy);
        _audio.PlayPvs(comp.FireSound, ent.Owner);
        _popup.PopupEntity(Loc.GetString("brimdemon-fire"), ent.Owner, PopupType.MediumCaution);
        DamageBeam(ent, comp.SecondPhase ? comp.SecondHitDamage : comp.BeamHitDamage);
    }

    private Vector2 AimPoint(EntityUid target, float lead)
    {
        return _transform.GetWorldPosition(target) + _physics.GetMapLinearVelocity(target) * lead;
    }

    private void Turn(Entity<BrimdemonComponent> ent, float frameTime)
    {
        var comp = ent.Comp;
        var maxSpeed = MathHelper.DegreesToRadians((comp.SecondPhase ? comp.SecondTurnSpeed : comp.FirstTurnSpeed) * comp.TurnScale);
        var accel = MathHelper.DegreesToRadians(comp.TurnAcceleration);
        var wanted = 0f;

        if (TryComp(comp.Target, out TransformComponent? target) && target.MapID == comp.Map)
        {
            var offset = AimPoint(comp.Target, comp.AimLead) - comp.Origin;
            if (offset.LengthSquared() >= 0.01f)
            {
                var error = (float) Angle.ShortestDistance(comp.Aim, offset.ToWorldAngle()).Theta;
                wanted = MathF.Sign(error) * MathF.Min(maxSpeed, MathF.Sqrt(2f * accel * MathF.Abs(error)));
            }
        }

        var step = accel * frameTime;
        comp.AimVelocity += Math.Clamp(wanted - comp.AimVelocity, -step, step);
        comp.AimVelocity = Math.Clamp(comp.AimVelocity, -maxSpeed, maxSpeed);

        var aim = comp.Aim + new Angle(comp.AimVelocity * frameTime);

        if (comp.Firing)
        {
            var arc = MathHelper.DegreesToRadians(comp.SecondPhase ? comp.SecondArc : comp.FirstArc) * comp.TurnScale;
            var turned = (float) Angle.ShortestDistance(comp.FireAim, aim).Theta;
            var clamped = Math.Clamp(turned, -arc, arc);
            if (clamped != turned)
                comp.AimVelocity = 0f;

            aim = comp.FireAim + new Angle(clamped);
        }

        comp.Aim = aim;
    }

    private void UpdateBeam(BrimdemonComponent comp)
    {
        foreach (var beam in comp.Beams)
        {
            var angle = comp.Aim + beam.Offset;
            var dir = angle.ToWorldVec();
            var clear = ClearDistance(comp.Map, comp.Origin, dir, comp.Range + 0.5f, out beam.Blocker);
            beam.Length = Math.Min(Math.Max(0, (int) MathF.Floor(clear - 0.5f + 0.21f)), beam.Cap);

            while (beam.Segments.Count > beam.Length)
            {
                QueueDel(beam.Segments[^1]);
                beam.Segments.RemoveAt(beam.Segments.Count - 1);
            }

            for (var i = 0; i < beam.Length; i++)
            {
                var proto = i == 0 ? comp.BeamStart
                    : i == beam.Length - 1 ? comp.BeamEnd
                    : i % 3 == 2 ? comp.BeamMidLit : comp.BeamMid;
                var coords = new MapCoordinates(comp.Origin + dir * (i + 1), comp.Map);

                if (i >= beam.Segments.Count)
                    beam.Segments.Add(Spawn(proto, coords));
                else if (MetaData(beam.Segments[i]).EntityPrototype?.ID != proto.Id)
                {
                    QueueDel(beam.Segments[i]);
                    beam.Segments[i] = Spawn(proto, coords);
                }
                else
                    _transform.SetMapCoordinates(beam.Segments[i], coords);

                _transform.SetWorldRotation(beam.Segments[i], angle);
            }
        }
    }

    private void DamageBeam(Entity<BrimdemonComponent> ent, DamageSpecifier damage, bool ramp = false)
    {
        var comp = ent.Comp;
        _mobs.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(comp.Origin, comp.Map), comp.Range + 1f, _mobs,
            LookupFlags.Dynamic | LookupFlags.Sundries);
        foreach (var mob in _mobs)
        {
            if (mob.Owner == ent.Owner || _mobState.IsIncapacitated(mob.Owner))
                continue;

            var offset = _transform.GetWorldPosition(mob.Owner) - comp.Origin;
            foreach (var beam in comp.Beams)
            {
                var dir = (comp.Aim + beam.Offset).ToWorldVec();
                var along = Vector2.Dot(offset, dir);
                var aside = MathF.Abs(offset.X * dir.Y - offset.Y * dir.X);
                if (along < 0.5f || along > beam.Length + 0.5f || aside > comp.BeamHalfWidth)
                    continue;

                var now = _timing.CurTime;
                if (!comp.Exposure.TryGetValue(mob.Owner, out var exposure)
                    || (now - exposure.Last).TotalSeconds > comp.RampGap)
                {
                    exposure = new BrimdemonExposure { Start = now, Last = now };
                    comp.Exposure[mob.Owner] = exposure;
                }

                exposure.Last = now;

                var applied = damage;
                if (ramp)
                {
                    var bonus = MathF.Min(comp.RampMax, (float) (now - exposure.Start).TotalSeconds * comp.RampPerSecond);
                    var total = damage.GetTotal().Float();
                    if (bonus > 0f && total > 0f)
                        applied = damage * (1f + bonus / total);
                }

                _damageable.TryChangeDamage(mob.Owner, applied, origin: ent.Owner);
                break;
            }
        }

        foreach (var beam in comp.Beams)
        {
            if (!comp.Retracting
                && beam.Blocker is { } blocker
                && !TerminatingOrDeleted(blocker)
                && IsBreakable(comp, blocker))
            {
                var ore = TryComp<OreVeinComponent>(blocker, out var vein) && vein.CurrentOre != null;
                _damageable.TryChangeDamage(blocker, ore ? comp.OreDamage : comp.WallDamage, origin: ent.Owner);
            }
        }
    }

    private static Angle SnapCardinal(Angle angle)
    {
        const float quarter = MathF.PI / 2f;
        return new Angle(MathF.Round((float) angle.Theta / quarter) * quarter);
    }

    private void Face(Entity<BrimdemonComponent> ent)
    {
        var difference = MathF.Abs((float) Angle.ShortestDistance(ent.Comp.Facing, ent.Comp.Aim).Theta);
        if (difference > MathHelper.DegreesToRadians(ent.Comp.FacingHysteresis))
            ent.Comp.Facing = SnapCardinal(ent.Comp.Aim);

        _transform.SetWorldRotation(ent.Owner, ent.Comp.Facing);
    }

    private void StartScream(Entity<BrimdemonComponent> ent, Vector2 offset)
    {
        var comp = ent.Comp;
        _steering.Unregister(ent.Owner);
        comp.ScreamPending = true;
        comp.ScreamAt = _timing.CurTime + TimeSpan.FromSeconds(comp.ScreamWindup);
        _transform.SetWorldRotation(ent.Owner, SnapCardinal(offset.ToWorldAngle()));
        _light.SetEnergy(ent.Owner, comp.PeakLightEnergy);
        _popup.PopupEntity(Loc.GetString("brimdemon-scream-windup"), ent.Owner, PopupType.SmallCaution);
    }

    private void DoScream(Entity<BrimdemonComponent> ent)
    {
        var comp = ent.Comp;
        comp.ScreamPending = false;
        comp.NextScream = _timing.CurTime + TimeSpan.FromSeconds(comp.ScreamCooldown);
        _light.SetEnergy(ent.Owner, comp.IdleLightEnergy);

        var xform = Transform(ent.Owner);
        var origin = _transform.GetWorldPosition(ent.Owner);

        _audio.PlayPvs(comp.ScreamSound, ent.Owner, AudioParams.Default.WithPitchScale(0.55f).WithVolume(4f));
        _popup.PopupEntity(Loc.GetString("brimdemon-scream"), ent.Owner, PopupType.MediumCaution);
        Spawn("BrimdemonBurstFlash", xform.Coordinates);

        _mobs.Clear();
        _lookup.GetEntitiesInRange(new MapCoordinates(origin, xform.MapID), comp.ScreamRange, _mobs,
            LookupFlags.Dynamic | LookupFlags.Sundries);
        foreach (var mob in _mobs)
        {
            if (mob.Owner == ent.Owner)
                continue;

            var offset = _transform.GetWorldPosition(mob.Owner) - origin;
            var distance = offset.Length();
            if (distance > comp.ScreamRange || _mobState.IsIncapacitated(mob.Owner))
                continue;

            var direction = distance < 0.05f ? _random.NextAngle().ToWorldVec() : offset / distance;
            var strength = 1f - 0.5f * (distance / comp.ScreamRange);
            _throwing.TryThrow(mob.Owner, direction * comp.ScreamPush * strength, comp.ScreamSpeed,
                user: ent.Owner, pushbackRatio: 0f, doSpin: false);
        }
    }

    private void ClearBeam(BrimdemonComponent comp)
    {
        foreach (var beam in comp.Beams)
        {
            foreach (var segment in beam.Segments)
            {
                QueueDel(segment);
            }
        }

        comp.Beams.Clear();
        comp.Exposure.Clear();
        comp.ChargeStream = _audio.Stop(comp.ChargeStream);
        comp.Charging = false;
        comp.Firing = false;
        comp.Retracting = false;
    }

    private void EndBeam(Entity<BrimdemonComponent> ent)
    {
        ClearBeam(ent.Comp);
        RemComp<NoRotateOnMoveComponent>(ent.Owner);
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
        ent.Comp.NextBeam = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.Cooldown);
        if (!TerminatingOrDeleted(ent.Owner))
            _light.SetEnergy(ent.Owner, ent.Comp.IdleLightEnergy);
        _appearance.SetData(ent.Owner, BrimdemonVisuals.State, BrimdemonVisualState.Idle);
    }

    private void OnAttacked(Entity<BrimdemonComponent> ent, ref AttackedEvent args)
    {
        if (!ent.Comp.Charging && !ent.Comp.Firing)
            return;

        var toAttacker = _transform.GetWorldPosition(args.User) - _transform.GetWorldPosition(ent.Owner);
        var forward = _transform.GetWorldRotation(ent.Owner).ToWorldVec();
        if (Vector2.Dot(toAttacker, forward) > 0.1f)
            return;

        _popup.PopupEntity(Loc.GetString("brimdemon-interrupted"), ent.Owner);
        EndBeam(ent);
    }

    private void OnMobState(Entity<BrimdemonComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead)
        {
            ent.Comp.BurstAt = null;
            RemComp<RequireProjectileTargetComponent>(ent.Owner);
            _light.SetEnabled(ent.Owner, true);
            _light.SetEnergy(ent.Owner, ent.Comp.IdleLightEnergy);
            _appearance.SetData(ent.Owner, BrimdemonVisuals.State, BrimdemonVisualState.Idle);
            return;
        }

        ClearBeam(ent.Comp);
        ent.Comp.ScreamPending = false;
        _light.SetEnabled(ent.Owner, false);
        EnsureComp<RequireProjectileTargetComponent>(ent.Owner);
        ent.Comp.BurstAt = _timing.CurTime + TimeSpan.FromSeconds(ent.Comp.BurstDelay);
        _appearance.SetData(ent.Owner, BrimdemonVisuals.State, BrimdemonVisualState.Dead);
        _audio.PlayPvs(ent.Comp.DeathSound, ent.Owner);
        _popup.PopupEntity(Loc.GetString("brimdemon-death"), ent.Owner, PopupType.SmallCaution);
    }

    private void OnRefreshSpeed(EntityUid uid, BrimdemonComponent comp, RefreshMovementSpeedModifiersEvent args)
    {
        if (comp.Firing)
            args.ModifySpeed(comp.FiringSpeedMultiplier);
    }

    private void OnShutdown(Entity<BrimdemonComponent> ent, ref ComponentShutdown args)
    {
        ClearBeam(ent.Comp);
    }

    private void Burst(Entity<BrimdemonComponent> ent)
    {
        ent.Comp.BurstAt = null;
        var xform = Transform(ent.Owner);
        _audio.PlayPvs(ent.Comp.BurstSound, ent.Owner);
        Spawn("BrimdemonBurstFlash", xform.Coordinates);
        Spawn("EffectSparks", xform.Coordinates);

        var center = _transform.GetWorldPosition(ent.Owner);
        _mobs.Clear();
        _lookup.GetEntitiesInRange(_transform.GetMapCoordinates(ent.Owner), 2.2f, _mobs,
            LookupFlags.Dynamic | LookupFlags.Sundries);
        foreach (var mob in _mobs)
        {
            var offset = _transform.GetWorldPosition(mob.Owner) - center;
            if (mob.Owner != ent.Owner && MathF.Abs(offset.X) <= 1.5f && MathF.Abs(offset.Y) <= 1.5f)
                _damageable.TryChangeDamage(mob.Owner, ent.Comp.BurstDamage, origin: ent.Owner);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BrimdemonComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.BurstAt is { } burst && now >= burst)
                Burst((uid, comp));

            if (comp.ScreamPending && now >= comp.ScreamAt)
                DoScream((uid, comp));

            if (!comp.Charging && !comp.Firing)
                continue;

            var xform = Transform(uid);
            if (xform.MapID != comp.Map)
            {
                EndBeam((uid, comp));
                continue;
            }

            comp.Origin = _transform.GetWorldPosition(uid);

            if (!comp.Retracting)
                Turn((uid, comp), frameTime);

            Face((uid, comp));

            if (comp.Charging)
            {
                var progress = Math.Clamp((float) (now - comp.ChargeStart).TotalSeconds / comp.ChargeDuration, 0f, 1f);
                _light.SetEnergy(uid, comp.IdleLightEnergy + (comp.PeakLightEnergy - comp.IdleLightEnergy) * progress);

                if (now >= comp.PhaseEnd)
                    Fire((uid, comp));

                continue;
            }

            if (!comp.Retracting && now >= comp.PhaseEnd)
            {
                comp.Retracting = true;
                comp.RetractStart = now;
                foreach (var beam in comp.Beams)
                {
                    beam.FullLength = beam.Length;
                }

                _appearance.SetData(uid, BrimdemonVisuals.State, BrimdemonVisualState.Idle);
            }

            if (comp.Retracting)
            {
                var shrink = Math.Clamp((float) (now - comp.RetractStart).TotalSeconds / comp.RetractTime, 0f, 1f);
                if (shrink >= 1f)
                {
                    EndBeam((uid, comp));
                    continue;
                }

                _light.SetEnergy(uid, comp.PeakLightEnergy - (comp.PeakLightEnergy - comp.IdleLightEnergy) * shrink);
                foreach (var beam in comp.Beams)
                {
                    beam.Cap = (int) MathF.Floor(beam.FullLength * (1f - shrink));
                }
            }

            UpdateBeam(comp);

            if (now < comp.NextTick)
                continue;

            comp.NextTick += TimeSpan.FromSeconds(comp.TickInterval);
            DamageBeam((uid, comp), comp.SecondPhase ? comp.SecondTickDamage : comp.BeamTickDamage, true);
        }
    }
}