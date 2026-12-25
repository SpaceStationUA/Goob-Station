// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Interaction;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Effect = Content.Shared._Pirate.Bitrunning.PirateBitrunningBossEffect;
using Kind = Content.Server._Pirate.Bitrunning.PirateBitrunningBossKind;

namespace Content.Server._Pirate.Bitrunning;

/// <summary>
/// Nova Sector's virtual megafauna. Telegraphs, movement and damage share grid-local coordinates.
/// Only the participating avatars can be targeted, including during a multi-hit attack.
/// </summary>
public sealed partial class PirateBitrunningBossSystem : EntitySystem
{
    [Dependency] private readonly PirateQuantumConsoleSystem _consoles = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly MobThresholdSystem _threshold = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private const float CombatRange = 16f;
    private static readonly TimeSpan ActiveInterval = TimeSpan.FromSeconds(0.1);
    private static readonly TimeSpan IdleInterval = TimeSpan.FromSeconds(0.5);
    private static readonly SoundSpecifier FireSound = new SoundPathSpecifier("/Audio/Magic/fireball.ogg");
    private static readonly SoundSpecifier KineticSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/kinetic_accel.ogg");
    private static readonly SoundSpecifier ClawSound = new SoundPathSpecifier("/Audio/Weapons/Xeno/alien_claw_flesh3.ogg");
    private static readonly SoundSpecifier BoltSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/laser_cannon.ogg");
    private static readonly SoundSpecifier BlastSound = new SoundPathSpecifier("/Audio/_Lavaland/Mobs/Bosses/hiero_blast.ogg");
    private static readonly SoundSpecifier IceSound = new SoundPathSpecifier("/Audio/Effects/glass_crack1.ogg");
    private static readonly SoundSpecifier SlamSound = new SoundPathSpecifier("/Audio/Effects/break_stone.ogg");

    private readonly List<EntityUid> _avatars = new();
    private TimeSpan _nextUpdate;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningBossComponent, MapInitEvent>(OnInit);
        SubscribeLocalEvent<PirateBitrunningBossComponent, BeforeDamageChangedEvent>(OnDamage);
        SubscribeLocalEvent<PirateBitrunningBossComponent, MobStateChangedEvent>(OnStateChanged);
    }

    private void OnInit(Entity<PirateBitrunningBossComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.Grid = Transform(ent).ParentUid;
    }

    private bool InDomain(EntityUid uid, PirateBitrunningBossComponent boss)
    {
        return !boss.Defeated && Transform(uid).ParentUid == boss.Grid &&
               TryComp<PirateBitrunningObjectiveComponent>(boss.Grid, out var objective) &&
               objective.Domain == boss.Domain;
    }

    private void OnDamage(Entity<PirateBitrunningBossComponent> ent, ref BeforeDamageChangedEvent args)
    {
        if (ent.Comp.Airborne)
        {
            args.Cancelled = true;
            return;
        }

        // Explosions carry no attacker. The boss needs at least one target it could retaliate against.
        if (args.OriginFlag == DamageableSystem.DamageOriginFlag.Explosion)
        {
            ent.Comp.Shelter ??= FindShelter(ent.Comp.Grid);
            if (FindTarget(ent.Owner, ent.Comp, Transform(ent).LocalPosition) == null)
                args.Cancelled = true;
            return;
        }

        if (args.Origin is not { } attacker || !HasComp<PirateBitrunningCombatantComponent>(attacker))
            return;

        ent.Comp.Shelter ??= FindShelter(ent.Comp.Grid);
        var origin = Transform(attacker);
        if (origin.ParentUid != ent.Comp.Grid || InShelter(ent.Comp, origin.LocalPosition) ||
            Vector2.DistanceSquared(origin.LocalPosition, Transform(ent).LocalPosition) > CombatRange * CombatRange)
            args.Cancelled = true;
    }

    private void OnStateChanged(Entity<PirateBitrunningBossComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || !InDomain(ent, ent.Comp))
            return;

        ent.Comp.Defeated = true;
        var grid = ent.Comp.Grid;
        SendWarnings(ent.Comp);
        RaiseLocalEvent(new PirateBitrunningBossDefeatedEvent(grid));
        QueueDel(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var now = _timing.CurTime;
        if (now < _nextUpdate)
            return;

        _nextUpdate = now + ActiveInterval;
        var query = EntityQueryEnumerator<PirateBitrunningBossComponent, TransformComponent, DamageableComponent>();
        while (query.MoveNext(out var uid, out var boss, out var transform, out var damageable))
        {
            if (now < boss.NextThink || !InDomain(uid, boss))
                continue;

            boss.NextThink = now + IdleInterval;
            boss.Shelter ??= FindShelter(boss.Grid);
            var target = FindTarget(uid, boss, transform.LocalPosition, _avatars);
            if (target == null && boss.Pending.Count == 0)
            {
                boss.ComboLeft = 0;
                continue;
            }

            boss.NextThink = now + ActiveInterval;
            ResolveStrikes(uid, boss, now);
            if (target is not { } victim || !_mobState.IsAlive(victim) || !InDomain(uid, boss))
                continue;

            var origin = transform.LocalPosition;
            var aim = Transform(victim).LocalPosition;
            var delta = aim - origin;
            var distance = delta.Length();
            var direction = distance > 0.001f ? delta / distance : Vector2.UnitY;
            var damage = damageable.TotalDamage.Float() / _threshold.GetThresholdForState(uid, MobState.Dead).Float();
            var angry = damage >= 0.5f;
            if (now >= boss.NextAttack && boss.Pending.Count == 0)
            {
                _transform.SetLocalRotation(uid, direction.ToWorldAngle(), transform);
                Attack(uid, boss, origin, aim, direction, damage, now);
                if (boss.Pending.Count > 0)
                    SendWarnings(boss);
            }

            if (boss.Airborne || boss.Pending.Count > 0)
                continue;

            if (distance <= 1.5f)
            {
                if (boss.Kind != Kind.BloodDrunkMiner && now >= boss.NextMelee)
                {
                    boss.NextMelee = now + TimeSpan.FromSeconds(angry ? 1 : 1.5);
                    Hit(uid, victim, Effect.Saw, boss.Kind == Kind.Wendigo ? 40 : 25);
                    _audio.PlayPvs(ClawSound, uid);
                }

                continue;
            }

            // The ranged bosses reposition through their own attacks.
            if (boss.Kind is Kind.Colossus or Kind.Hierophant || distance < 2f)
                continue;

            var step = boss.Kind == Kind.BloodDrunkMiner ? 0.4f : angry ? 0.3f : 0.2f;
            Move(uid, boss, origin + direction * step);
        }
    }

    private Vector2? FindShelter(EntityUid grid)
    {
        var query = EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent, TransformComponent>();
        while (query.MoveNext(out _, out _, out var transform))
        {
            if (transform.ParentUid == grid)
                return transform.LocalPosition;
        }

        return null;
    }

    private static bool InShelter(PirateBitrunningBossComponent boss, Vector2 point)
    {
        // Protect the entire 7x6 landing pad, including the door during ejection.
        return boss.Shelter is { } pad && MathF.Abs(pad.X - point.X - 2) < 3.5f &&
               MathF.Abs(pad.Y - point.Y - 0.5f) < 3f;
    }

    private EntityUid? FindTarget(EntityUid uid, PirateBitrunningBossComponent boss, Vector2 origin,
        List<EntityUid>? targets = null)
    {
        targets?.Clear();
        EntityUid? closest = null;
        var best = float.PositiveInfinity;
        var query = EntityQueryEnumerator<PirateBitrunningCombatantComponent, TransformComponent>();
        while (query.MoveNext(out var avatar, out _, out var transform))
        {
            if (transform.ParentUid != boss.Grid || !_mobState.IsAlive(avatar) ||
                InShelter(boss, transform.LocalPosition))
                continue;

            var distance = Vector2.DistanceSquared(origin, transform.LocalPosition);
            if (distance > CombatRange * CombatRange || !_interaction.InRangeUnobstructed(uid, avatar, CombatRange, overlapCheck: false))
                continue;

            // Damage callbacks can run while ResolveStrikes is iterating the current targets.
            if (targets == null)
                return avatar;

            targets.Add(avatar);
            if (distance < best)
            {
                best = distance;
                closest = avatar;
            }
        }

        return closest;
    }

    private void Move(EntityUid uid, PirateBitrunningBossComponent boss, Vector2 position)
    {
        if (InShelter(boss, position) || !TryComp<MapGridComponent>(boss.Grid, out var mapGrid) ||
            !_map.TryGetTileRef(boss.Grid, mapGrid, Tile(position), out var tile) || tile.Tile.IsEmpty ||
            !_interaction.InRangeUnobstructed(uid, new EntityCoordinates(boss.Grid, position), 18f))
            return;

        _transform.SetLocalPosition(uid, position);
    }

    private void ResolveStrikes(EntityUid uid, PirateBitrunningBossComponent boss, TimeSpan now)
    {
        for (var i = boss.Pending.Count - 1; i >= 0; i--)
        {
            var strike = boss.Pending[i];
            if (strike.Warning.Impact > now)
                continue;

            boss.Pending.RemoveAt(i);
            if (strike.Destination is { } destination)
                Move(uid, boss, destination);

            if (boss.Airborne && strike.Destination != null)
            {
                boss.Airborne = false;
                _appearance.SetData(uid, PirateBitrunningBossVisuals.Airborne, false);
            }

            var sound = strike.Warning.Effect switch
            {
                Effect.Fire or Effect.Lava => FireSound,
                Effect.Kinetic => KineticSound,
                Effect.DeathBolt => BoltSound,
                Effect.Blast => BlastSound,
                Effect.Ice => IceSound,
                Effect.Slam => SlamSound,
                _ => ClawSound,
            };
            _audio.PlayPvs(sound, uid, AudioParams.Default.WithVolume(-5));
            foreach (var avatar in _avatars)
            {
                // Re-evaluate the tile at impact. Crossing two rays never causes double damage.
                if (TerminatingOrDeleted(avatar))
                    continue;
                var transform = Transform(avatar);
                if (transform.ParentUid == boss.Grid &&
                    HasComp<PirateBitrunningCombatantComponent>(avatar) &&
                    Array.IndexOf(strike.Warning.Tiles, Tile(transform.LocalPosition)) >= 0)
                    Hit(uid, avatar, strike.Warning.Effect, strike.Damage);
            }
        }
    }

    private void Hit(EntityUid uid, EntityUid victim, Effect effect, int amount)
    {
        ProtoId<DamageTypePrototype> type = effect switch
        {
            Effect.Fire or Effect.Lava or Effect.DeathBolt => "Heat",
            Effect.Saw or Effect.Blood => "Slash",
            Effect.Ice => "Cold",
            _ => "Blunt",
        };

        _damage.TryChangeDamage(victim, new DamageSpecifier(_prototypes.Index(type), amount), origin: uid);
    }

    private static Vector2i Tile(Vector2 point) => new((int) MathF.Floor(point.X), (int) MathF.Floor(point.Y));

    private void Warn(PirateBitrunningBossComponent boss, Effect effect, Vector2i[] tiles, int amount,
        double delay, Vector2? destination = null, double offset = 0)
    {
        var start = _timing.CurTime + TimeSpan.FromSeconds(offset);
        var impact = start + TimeSpan.FromSeconds(delay);
        var warning = new PirateBitrunningBossWarning(effect, tiles, start, impact);
        boss.Pending.Add(new PirateBitrunningBossStrike(warning, amount, destination));
    }

    private void SendWarnings(PirateBitrunningBossComponent boss)
    {
        var warnings = new PirateBitrunningBossWarning[boss.Defeated ? 0 : boss.Pending.Count];
        for (var i = 0; i < warnings.Length; i++)
            warnings[i] = boss.Pending[i].Warning;

        var recipients = Filter.BroadcastGrid(boss.Grid);
        _consoles.AddCameraViewers(boss.Grid, recipients);
        RaiseNetworkEvent(new PirateBitrunningBossAttackEvent(GetNetEntity(boss.Grid), warnings), recipients);
    }
}
