// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from DeltaV-Station/Delta-v #4105, de592653.

using System.Numerics;
using Content.Server.Explosion.Components;
using Content.Server.StationEvents.Events;
using Content.Server.Traitor.Uplink;
using Content.Shared._EinsteinEngines.Flight;
using Content.Shared.Chemistry.Components.SolutionManager;
using Content.Shared.Cuffs;
using Content.Shared.Cuffs.Components;
using Content.Shared.Damage;
using Content.Shared.Damage.Systems;
using Content.Shared.Explosion.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item;
using Content.Shared.Magic.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Station.Components;
using Content.Shared.Throwing;
using Content.Shared.Trigger.Components;
using Content.Shared.Trigger.Components.Effects;
using Content.Shared.Trigger.Components.Triggers;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(RandomAnimationRule))]
public sealed partial class RandomAnimationRuleComponent : Component
{
    [DataField(required: true)]
    public HashSet<EntProtoId> Items = new();

    [DataField(required: true)]
    public DamageSpecifier HitDamage = default!;

    [DataField]
    public TimeSpan HitCooldown = TimeSpan.FromSeconds(2);

    public readonly List<AnimatedItem> Animated = new();
    public TimeSpan NextMove;

    public sealed record AnimatedItem(EntityUid Item, EntityUid Grid, TimeSpan Until)
    {
        public TimeSpan NextHit;
    }
}

public sealed class RandomAnimationRule : StationEventSystem<RandomAnimationRuleComponent>
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedCuffableSystem _cuffs = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMeleeWeaponSystem _melee = default!;

    private const float HitRange = 1.5f;
    private static readonly SoundSpecifier HitSound = new SoundCollectionSpecifier("Punch");
    private readonly List<(EntityUid Player, EntityUid Grid, Vector2 Position)> _targets = new();

    protected override void Started(EntityUid uid, RandomAnimationRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        // Overlapping admin starts must not give one item two independent attack timers.
        var alreadyAnimated = new HashSet<EntityUid>();
        var active = QueryActiveRules();
        while (active.MoveNext(out _, out _, out var animation, out _))
        {
            foreach (var animated in animation.Animated)
                alreadyAnimated.Add(animated.Item);
        }

        var candidates = new List<(EntityUid Item, EntityUid Grid)>();
        var query = EntityQueryEnumerator<AnimateableComponent, ItemComponent, TransformComponent, PhysicsComponent>();
        while (query.MoveNext(out var item, out _, out _, out var xform, out var body))
        {
            if (xform.GridUid is not { } grid || alreadyAnimated.Contains(item) ||
                !CanMove(item, grid, xform, body, component) ||
                CompOrNull<StationMemberComponent>(grid)?.Station != station)
                continue;

            candidates.Add((item, grid));
        }

        var count = RobustRandom.Next(40, 61);
        for (var i = 0; i < count && candidates.Count > 0; i++)
        {
            var (item, grid) = RobustRandom.PickAndTake(candidates);
            var until = Timing.CurTime + TimeSpan.FromSeconds(RobustRandom.NextFloat(15f, 30f));
            component.Animated.Add(new(item, grid, until));
        }
    }

    // Only loose items on their original grid. Recheck every move in case an item was picked up,
    // thrown, modified or armed. A bump never activates the item's own weapon or triggers.
    private bool CanMove(EntityUid item, EntityUid grid, TransformComponent xform, PhysicsComponent body,
        RandomAnimationRuleComponent component)
    {
        return xform.ParentUid == grid && !xform.Anchored && body.BodyType == BodyType.Dynamic &&
               body.BodyStatus == BodyStatus.OnGround && body.CanCollide &&
               MetaData(item).EntityPrototype is { } prototype && component.Items.Contains(prototype.ID) &&
               TryComp<FixturesComponent>(item, out var fixtures) && fixtures.FixtureCount > 0 &&
               !HasComp<ThrownItemComponent>(item) && !HasComp<GunComponent>(item) &&
               !HasComp<UplinkComponent>(item) && !HasPayload(item) &&
               !HasComp<ExplosiveComponent>(item) && !HasComp<ExplosionOnTriggerComponent>(item) &&
               !HasComp<ScatteringGrenadeComponent>(item) && !HasComp<ProjectileGrenadeComponent>(item) &&
               !HasComp<TimerTriggerComponent>(item) && !HasComp<TriggerOnCollideComponent>(item);
    }

    // Plushies and rubber ducks can conceal an armed payload.
    private bool HasPayload(EntityUid item)
    {
        if (!TryComp<ContainerManagerComponent>(item, out var manager))
            return false;

        foreach (var container in _containers.GetAllContainers(item, manager))
        {
            // Edible plushies and snacks store their own ingredients in a solution slot.
            if (container is ContainerSlot { ContainedEntity: { } contents } && HasComp<ContainedSolutionComponent>(contents))
                continue;

            if (container.Count > 0)
                return true;
        }

        return false;
    }

    protected override void ActiveTick(EntityUid uid, RandomAnimationRuleComponent component,
        GameRuleComponent gameRule, float frameTime)
    {
        if (Timing.CurTime < component.NextMove)
            return;

        component.NextMove = Timing.CurTime + TimeSpan.FromSeconds(0.15);
        var actors = EntityQueryEnumerator<ActorComponent, MobStateComponent, TransformComponent>();
        while (actors.MoveNext(out var player, out _, out var mob, out var xform))
        {
            if (xform.GridUid is { } grid && xform.ParentUid == grid && _mobState.IsAlive(player, mob))
                _targets.Add((player, grid, _transform.GetWorldPosition(xform)));
        }

        for (var i = component.Animated.Count - 1; i >= 0; i--)
        {
            var animated = component.Animated[i];
            var (item, grid, until) = animated;
            if (!TryComp<PhysicsComponent>(item, out var body) ||
                !CanMove(item, grid, Transform(item), body, component))
            {
                component.Animated.RemoveAt(i);
                continue;
            }

            if (Timing.CurTime >= until)
            {
                _physics.SetLinearVelocity(item, Vector2.Zero, body: body);
                component.Animated.RemoveAt(i);
                continue;
            }

            if (!Move(animated, body, component))
                component.Animated.RemoveAt(i);
        }

        _targets.Clear();
        if (component.Animated.Count == 0)
            GameTicker.EndGameRule(uid, gameRule);
    }

    private bool Move(RandomAnimationRuleComponent.AnimatedItem animated, PhysicsComponent body,
        RandomAnimationRuleComponent component)
    {
        var (item, grid, _) = animated;
        var cuffs = HasComp<HandcuffComponent>(item);
        var position = _transform.GetWorldPosition(item);
        var nearest = 8f * 8f;
        var target = EntityUid.Invalid;
        var delta = Vector2.Zero;
        foreach (var (player, playerGrid, playerPosition) in _targets)
        {
            if (playerGrid != grid)
                continue;

            var distance = Vector2.DistanceSquared(position, playerPosition);
            if (distance >= nearest || cuffs && !CanCuff(player))
                continue;

            nearest = distance;
            delta = playerPosition - position;
            target = player;
        }

        if (cuffs && nearest < 0.7f * 0.7f)
        {
            // One attempt per pair. The standard cuff system checks line of sight and moves the
            // actual cuffs into the target's container, preserving normal breakout and removal.
            _physics.SetLinearVelocity(item, Vector2.Zero, body: body);
            if (_cuffs.TryAddNewCuffs(target, target, item))
                _popup.PopupEntity(Loc.GetString("pirate-animated-handcuffs"), target, target);

            return false;
        }

        // Keep circling between strikes. Cuffs only attempt to restrain their target.
        var direction = nearest < 0.01f || !target.IsValid()
            ? RobustRandom.NextAngle().ToVec()
            : Vector2.Normalize(delta);
        if (!cuffs && nearest < HitRange * HitRange)
        {
            if (Timing.CurTime >= animated.NextHit && _mobState.IsAlive(target) &&
                _interaction.InRangeUnobstructed(item, target, HitRange, overlapCheck: false))
            {
                animated.NextHit = Timing.CurTime + component.HitCooldown;
                var offset = Transform(target).LocalPosition - Transform(item).LocalPosition;
                if (offset.LengthSquared() > 0.001f)
                    _melee.DoLunge(item, item, Angle.Zero, offset, null, Angle.Zero, false, predicted: false);

                if (_damage.TryChangeDamage(target, component.HitDamage, origin: item, canMiss: false))
                    Audio.PlayPvs(HitSound, item);
            }

            direction = new Vector2(-direction.Y, direction.X);
        }

        _physics.SetLinearVelocity(item, direction * (cuffs ? 3.5f : 2.5f), body: body);
        return true;
    }

    private bool CanCuff(EntityUid player)
    {
        return TryComp<CuffableComponent>(player, out var cuffable) &&
               !_cuffs.TryGetLastCuff((player, cuffable), out _) &&
               _hands.GetHandCount(player) >= 2 &&
               !(TryComp<FlightComponent>(player, out var flight) && flight.On);
    }

    protected override void Ended(EntityUid uid, RandomAnimationRuleComponent component,
        GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        foreach (var (item, grid, _) in component.Animated)
        {
            if (TryComp<PhysicsComponent>(item, out var body) && CanMove(item, grid, Transform(item), body, component))
                _physics.SetLinearVelocity(item, Vector2.Zero, body: body);
        }

        component.Animated.Clear();
        base.Ended(uid, component, gameRule, args);
    }
}
