// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.Stunnable;
using Content.Server.NPC.Components;
using Content.Shared._Lavaland.TileChaser;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Projectiles;
using Content.Shared.Throwing;
using Content.Shared.Weapons.Marker;
using Content.Shared.Weapons.Melee.Events;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Containers;
using Robust.Shared.Prototypes;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningOffensiveBlastComponent : Component;

/// <summary>Lavaland relays shots and melee hits only to the installed upgrades.</summary>
public sealed partial class PirateBitrunningPremiumSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ThrowingSystem _throwing = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly ItemSlotsSystem _slots = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MovementModStatusSystem _movement = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;

    private static readonly ProtoId<NpcFactionPrototype> Lavafauna = "Lavafauna";
    private static readonly EntProtoId WolfSpeed = "PirateBitrunningWolfSpeed";
    private static readonly SoundSpecifier MagmaSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Gunshots/kinetic_accel.ogg");

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningPremiumComponent, GunShotEvent>(OnShot);
        SubscribeLocalEvent<PirateBitrunningShotComponent, ProjectileHitEvent>(OnHit);
        SubscribeLocalEvent<PirateBitrunningOffensiveBlastComponent, ProjectileHitEvent>(OnBlastHit);
        SubscribeLocalEvent<PirateBitrunningOffensiveBlastComponent, TimedDespawnEvent>(OnBlastExpired);
        SubscribeLocalEvent<PirateBitrunningBountyTargetComponent, MobStateChangedEvent>(OnDeath);
        SubscribeLocalEvent<PirateBitrunningPremiumComponent, MeleeHitEvent>(OnMelee);
        SubscribeLocalEvent<PirateBitrunningPremiumComponent, EntGotRemovedFromContainerMessage>(OnRemoved);
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, DamageChangedEvent>(OnCombatantDamaged);
        SubscribeLocalEvent<PirateBitrunningMinerWardComponent, BeforeStunEvent>(OnStun);
        SubscribeLocalEvent<PirateBitrunningMinerWardComponent, DamageModifyEvent>(OnDamage);
    }

    private void OnBlastHit(Entity<PirateBitrunningOffensiveBlastComponent> ent, ref ProjectileHitEvent args)
    {
        // The normal projectile event already damages its direct target.
        RemComp<PirateBitrunningOffensiveBlastComponent>(ent);
        Blast(args.Target, args.Shooter, args.Damage);
    }

    private void OnBlastExpired(Entity<PirateBitrunningOffensiveBlastComponent> ent, ref TimedDespawnEvent args)
    {
        if (TryComp<ProjectileComponent>(ent, out var bolt) && !bolt.ProjectileSpent)
            Blast(ent.Owner, bolt.Shooter, bolt.Damage * _damage.UniversalProjectileDamageModifier);
    }

    private void Blast(EntityUid center, EntityUid? shooter, DamageSpecifier damage)
    {
        var transform = Transform(center);
        var position = _transform.GetGridOrMapTilePosition(center, transform);
        SpawnAttachedTo("PirateBitrunningBlastEffect", transform.Coordinates);

        // Nova checks the nine surrounding tiles and the MOB_MINING biotype.
        // Pirate's virtual megafauna are isolated from the normal Lavafauna faction.
        foreach (var (uid, state) in _lookup.GetEntitiesInRange<MobStateComponent>(
                     transform.Coordinates, 3f, LookupFlags.Uncontained))
        {
            if (uid == shooter || uid == center || !_mob.IsAlive(uid, state) ||
                Transform(uid).GridUid != transform.GridUid ||
                !HasComp<PirateBitrunningBossComponent>(uid) && !_factions.IsMember(uid, Lavafauna))
                continue;

            var offset = _transform.GetGridOrMapTilePosition(uid) - position;
            if (Math.Abs(offset.X) <= 1 && Math.Abs(offset.Y) <= 1)
                _damage.TryChangeDamage(uid, damage, origin: shooter);
        }
    }

    private void OnShot(Entity<PirateBitrunningPremiumComponent> ent, ref GunShotEvent args)
    {
        if (!HasComp<PirateBitrunningAvatarComponent>(args.User))
            return;

        if (ent.Comp.Effect == PirateBitrunningUpgrade.LegionSkull)
        {
            // Single-shot recharge resets to the base cooldown even with a fire rate upgrade.
            var weapon = Transform(ent).ParentUid;
            if (TryComp<RechargeBasicEntityAmmoComponent>(weapon, out var recharge))
                SetRecharge(weapon, Math.Max(0, recharge.RechargeCooldown - 0.3));
            return;
        }

        if (ent.Comp.Effect is not (PirateBitrunningUpgrade.Repeater or PirateBitrunningUpgrade.Bounty or PirateBitrunningUpgrade.Resonator))
            return;

        foreach (var (ammo, _) in args.Ammo)
        {
            if (ammo is not { } projectile || !HasComp<ProjectileComponent>(projectile))
                continue;

            var shot = EnsureComp<PirateBitrunningShotComponent>(projectile);
            switch (ent.Comp.Effect)
            {
                case PirateBitrunningUpgrade.Repeater:
                    shot.RepeaterGun = Transform(ent).ParentUid;
                    SetRecharge(shot.RepeaterGun.Value, 3);
                    break;
                case PirateBitrunningUpgrade.Resonator:
                    shot.Resonator = ent.Owner;
                    break;
                case PirateBitrunningUpgrade.Bounty:
                    shot.Bounty = ent.Owner;
                    break;
            }
        }
    }

    private void SetRecharge(EntityUid gun, double seconds)
    {
        if (!TryComp<RechargeBasicEntityAmmoComponent>(gun, out var recharge))
            return;

        recharge.NextCharge = _timing.CurTime + TimeSpan.FromSeconds(seconds);
        Dirty(gun, recharge);
    }

    private void OnHit(Entity<PirateBitrunningShotComponent> ent, ref ProjectileHitEvent args)
    {
        if (!_mob.IsAlive(args.Target))
            return;

        if (ent.Comp.RepeaterGun is { } gun)
            SetRecharge(gun, 0.75);

        if (TryComp<PirateBitrunningPremiumComponent>(ent.Comp.Resonator, out var resonator) &&
            MarkHit(resonator, args.Target))
            args.Damage += new DamageSpecifier { DamageDict = { ["Blunt"] = 15 } };

        if (ent.Comp.Bounty is not { } module || !TryComp<PirateBitrunningPremiumComponent>(module, out var bounty) ||
            MetaData(args.Target).EntityPrototype is not { } target)
            return;

        if (bounty.Bounties != null && bounty.Bounties.TryGetValue(target.ID, out var bonus))
            args.Damage += new DamageSpecifier { DamageDict = { ["Blunt"] = bonus } };

        EnsureComp<PirateBitrunningBountyTargetComponent>(args.Target).Assists.Add(module);
    }

    private void OnDeath(Entity<PirateBitrunningBountyTargetComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Dead || MetaData(ent).EntityPrototype is not { } target)
            return;

        foreach (var module in ent.Comp.Assists)
        {
            if (!TryComp<PirateBitrunningPremiumComponent>(module, out var bounty))
                continue;

            var bonuses = bounty.Bounties ??= new();
            bonuses[target.ID] = FixedPoint2.Min(25, bonuses.GetValueOrDefault(target.ID) + FixedPoint2.New(1.25f));
        }

        ent.Comp.Assists.Clear();
    }

    // The station crusher has no built-in ranged marker. Two successive hits also trigger
    // a trophy so a single trophy disk works without the optional blaster tubes.
    private bool MarkHit(PirateBitrunningPremiumComponent upgrade, EntityUid target)
    {
        if (upgrade.LastTarget == target && upgrade.MarkExpires > _timing.CurTime)
        {
            upgrade.LastTarget = null;
            return true;
        }

        upgrade.LastTarget = target;
        upgrade.MarkExpires = _timing.CurTime + TimeSpan.FromSeconds(5);
        return false;
    }

    private void OnRemoved(Entity<PirateBitrunningPremiumComponent> ent, ref EntGotRemovedFromContainerMessage args)
    {
        ClearMagmaMark(ent);
        ent.Comp.LastTarget = null;
    }

    private void ClearMagmaMark(Entity<PirateBitrunningPremiumComponent> ent)
    {
        if (ent.Comp.Effect == PirateBitrunningUpgrade.MagmaWing && ent.Comp.LastTarget is { } previous &&
            TryComp<PirateBitrunningMagmaMarkComponent>(previous, out var mark) && mark.Trophy == ent.Owner)
            RemComp<PirateBitrunningMagmaMarkComponent>(previous);
    }

    private void OnMelee(Entity<PirateBitrunningPremiumComponent> ent, ref MeleeHitEvent args)
    {
        if (!args.IsHit || ent.Comp.Effect == PirateBitrunningUpgrade.LegionSkull ||
            !HasComp<PirateBitrunningAvatarComponent>(args.User))
            return;

        foreach (var target in args.HitEntities)
        {
            if (!_mob.IsAlive(target) || target == args.User || _factions.IsEntityFriendly(args.User, target))
                continue;

            ClearMagmaMark(ent);
            var detonate = TryComp<DamageMarkerComponent>(target, out var marker) && marker.Marker == args.Weapon ||
                MarkHit(ent.Comp, target);
            if (!detonate && ent.Comp.Effect == PirateBitrunningUpgrade.MagmaWing)
            {
                var mark = EnsureComp<PirateBitrunningMagmaMarkComponent>(target);
                mark.Weapon = args.Weapon;
                mark.Trophy = ent.Owner;
            }

            if (ent.Comp.Effect == PirateBitrunningUpgrade.DemonClaws)
            {
                var multiplier = detonate ? 5 : 1;
                args.BonusDamage += new DamageSpecifier { DamageDict = { ["Slash"] = 2 * multiplier } };
                _damage.TryChangeDamage(args.User, new DamageSpecifier
                {
                    DamageDict = { ["Slash"] = -multiplier, ["Blunt"] = -multiplier, ["Piercing"] = -multiplier },
                }, ignoreResistances: true, interruptsDoAfters: false,
                    targetPart: TargetBodyPart.All, splitDamage: SplitDamageBehavior.SplitEnsureAll);
            }

            if (detonate)
            {
                ent.Comp.LastTarget = null;
                Detonate(ent.Comp, args.User, target);
            }

            // A wide swing can activate each trophy at most once.
            break;
        }
    }

    // Damage includes scripted boss attacks, which do not raise normal melee hit events.
    private void OnCombatantDamaged(Entity<PirateBitrunningCombatantComponent> ent, ref DamageChangedEvent args)
    {
        if (!args.DamageIncreased || args.Origin is not { } attacker || attacker == ent.Owner)
            return;

        DamageSpecifier damage;
        EntityUid weapon;
        PirateBitrunningPremiumComponent? wing;
        var sound = MagmaSound;
        if (TryComp<DamageMarkerComponent>(attacker, out var marker) && marker.EndTime > _timing.CurTime)
        {
            weapon = marker.Marker;
            if (!TryComp<PirateBitrunningPremiumComponent>(_slots.GetItemOrNull(weapon, "upgrade_slot_blade"), out wing) ||
                wing.Effect != PirateBitrunningUpgrade.MagmaWing)
                return;

            damage = marker.Damage;
            sound = marker.Sound ?? sound;
            RemComp<DamageMarkerComponent>(attacker);
        }
        else
        {
            if (!TryComp<PirateBitrunningMagmaMarkComponent>(attacker, out var mark) ||
                !TryComp<PirateBitrunningPremiumComponent>(mark.Trophy, out wing) || wing.LastTarget != attacker ||
                wing.MarkExpires <= _timing.CurTime ||
                _slots.GetItemOrNull(mark.Weapon, "upgrade_slot_blade") != mark.Trophy)
                return;

            weapon = mark.Weapon;
            // Match the virtual blaster's BulletCharge bonus.
            damage = new DamageSpecifier { DamageDict = { ["Blunt"] = 15, ["Slash"] = 5 } };
        }

        wing.LastTarget = null;
        RemComp<PirateBitrunningMagmaMarkComponent>(attacker);
        var user = _hands.GetActiveItem(ent.Owner) == weapon ? ent.Owner : (EntityUid?) null;
        if (user is { } wielder &&
            TryComp<PirateBitrunningPremiumComponent>(_slots.GetItemOrNull(weapon, "upgrade_slot_handle"), out var handle))
        {
            handle.LastTarget = null;
            Detonate(handle, wielder, attacker);
        }

        _audio.PlayPvs(sound, attacker);
        _damage.TryChangeDamage(attacker, damage, origin: user);
    }

    private void Detonate(PirateBitrunningPremiumComponent upgrade, EntityUid user, EntityUid target)
    {
        switch (upgrade.Effect)
        {
            case PirateBitrunningUpgrade.WatcherWing:
                if (TryComp<PirateBitrunningBossComponent>(target, out var boss))
                {
                    var now = _timing.CurTime;
                    boss.NextAttack = (boss.NextAttack > now ? boss.NextAttack : now) + TimeSpan.FromSeconds(0.5);
                }
                if (TryComp<NPCRangedCombatComponent>(target, out var ranged))
                    ranged.ShootAccumulator = Math.Min(ranged.ShootAccumulator, ranged.ShootDelay) - 0.5f;
                break;
            case PirateBitrunningUpgrade.WolfEar:
                _movement.TryUpdateMovementSpeedModDuration(user, WolfSpeed, TimeSpan.FromSeconds(1), 1.25f);
                break;
            case PirateBitrunningUpgrade.IceWing:
                Push(user, target, 1);
                break;
            case PirateBitrunningUpgrade.MinerEye:
                EnsureComp<PirateBitrunningMinerWardComponent>(user).Expires = _timing.CurTime + TimeSpan.FromSeconds(1);
                break;
            case PirateBitrunningUpgrade.TailSpike:
                foreach (var (other, state) in _lookup.GetEntitiesInRange<MobStateComponent>(
                             Transform(target).Coordinates, 2f, LookupFlags.Uncontained))
                {
                    if (other == user || !_mob.IsAlive(other, state) || _factions.IsEntityFriendly(user, other))
                        continue;

                    _damage.TryChangeDamage(other, new DamageSpecifier { DamageDict = { ["Heat"] = 5 } }, origin: user);
                    Push(other, user, 2);
                }

                break;
            case PirateBitrunningUpgrade.VortexTalisman:
                var chaser = SpawnAttachedTo("PirateBitrunnerVortexChaser", Transform(user).Coordinates);
                var component = Comp<TileChaserComponent>(chaser);
                component.Target = target;
                Dirty(chaser, component);
                break;
            case PirateBitrunningUpgrade.DemonCube when _timing.CurTime >= upgrade.NextSummon:
                upgrade.NextSummon = _timing.CurTime + TimeSpan.FromSeconds(30);
                for (var i = 0; i < 2; i++)
                    SpawnAttachedTo("PirateBitrunnerIceSpirit", Transform(target).Coordinates);
                break;
        }
    }

    private void Push(EntityUid who, EntityUid awayFrom, float distance)
    {
        var delta = _transform.GetWorldPosition(who) - _transform.GetWorldPosition(awayFrom);
        if (delta.LengthSquared() > 0.001f)
            _throwing.TryThrow(who, Vector2.Normalize(delta) * distance, 5f, recoil: false, doSpin: false);
    }

    private void OnStun(Entity<PirateBitrunningMinerWardComponent> ent, ref BeforeStunEvent args)
    {
        if (ent.Comp.Expires > _timing.CurTime)
            args.Cancelled = true;
    }

    private void OnDamage(EntityUid uid, PirateBitrunningMinerWardComponent component, DamageModifyEvent args)
    {
        if (component.Expires > _timing.CurTime && args.Damage.GetTotal() > FixedPoint2.Zero)
            args.Damage *= 0.1f;
    }
}
