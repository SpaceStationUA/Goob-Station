using Content.Server.Fluids.EntitySystems;
using Content.Server.Hands.Systems;
using Content.Server.NPC.Queries;
using Content.Server.NPC.Queries.Considerations;
using Content.Server.NPC.Queries.Curves;
using Content.Server.NPC.Queries.Queries;
using Content.Server.Nutrition.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Fluids.Components;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components; // Goobstation
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.Nutrition.Components;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Storage.Components;
using Content.Shared.Stunnable;
using Content.Shared.Tools.Systems;
using Content.Shared.Turrets;
using Content.Shared.Weapons.Melee;
using Content.Shared.Weapons.Ranged.Components;
using Content.Shared.Weapons.Ranged.Events;
using Content.Shared.Whitelist;
using Microsoft.Extensions.ObjectPool;
using Robust.Server.Containers;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;
using Content.Shared.Atmos.Components;
using System.Numerics;
using Content.Shared.Damage.Components;
using Content.Shared.Temperature.Components;
using Content.Server._Goobstation.Wizard.NPC;
using Content.Shared.Foldable;
using Content.Shared.Wieldable;
using Content.Shared.Wieldable.Components;
using Content.Server.Nutrition.EntitySystems;
using Content.Server.Body.Systems;
using Content.Shared.FixedPoint; // Goobstation start
using Content.Shared.Chemistry.Reagent;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.Body.Systems;
using Content.Server.Body.Components;
using Content.Shared.Body.Organ; // Goobstation
using Content.Shared.Chemistry.Components;
using Content.Shared.EntityEffects.Effects.Body;
using Content.Shared.EntityEffects.Effects.Solution;
using Content.Shared.EntityEffects.Effects.Damage; // Goobstation end
using Content.Shared.Stealth.Components;
using Content.Shared._Pirate.Coffeemaker.Components;

namespace Content.Server.NPC.Systems;

/// <summary>
/// Handles utility queries for NPCs.
/// </summary>
public sealed partial class NPCUtilitySystem : EntitySystem // Goob
{
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly ContainerSystem _container = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly HandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly IngestionSystem _ingestion = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PuddleSystem _puddle = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly WeldableSystem _weldable = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelistSystem = default!;
    [Dependency] private readonly MobThresholdSystem _thresholdSystem = default!;
    [Dependency] private readonly TurretTargetSettingsSystem _turretTargetSettings = default!;
    [Dependency] private readonly SharedWieldableSystem _wieldable = default!; // Goobstation start
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly MetabolizerSystem _metabolizer = default!;
    // Goobstation end

    private EntityQuery<PuddleComponent> _puddleQuery;
    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<DamageableComponent> _damageableQuery;
    private EntityQuery<MobThresholdsComponent> _mobThresholdsQuery;
    private EntityQuery<HungerComponent> _hungerQuery;
    private EntityQuery<ThirstComponent> _thirstQuery;
    private EntityQuery<BadFoodComponent> _badFoodQuery;
    private EntityQuery<BadDrinkComponent> _badDrinkQuery;
    private EntityQuery<IgnoreBadFoodComponent> _ignoreBadFoodQuery;
    private EntityQuery<MeleeWeaponComponent> _meleeWeaponQuery;
    private EntityQuery<FoldableComponent> _foldableQuery;
    private EntityQuery<FlammableComponent> _flammableQuery;
    private EntityQuery<StunnedComponent> _stunnedQuery;
    private EntityQuery<TemperatureComponent> _temperatureQuery;
    private EntityQuery<GunComponent> _gunQuery;
    private EntityQuery<WieldableComponent> _wieldableQuery;
    private EntityQuery<GunRequiresWieldComponent> _gunRequiresWieldQuery;
    private EntityQuery<TurretTargetSettingsComponent> _turretTargetSettingsQuery;
    private EntityQuery<EntityStorageComponent> _entityStorageQuery;
    private EntityQuery<BallisticAmmoProviderComponent> _ballisticAmmoProviderQuery;
    private EntityQuery<EdibleComponent> _edibleQuery;
    private EntityQuery<NpcFactionMemberComponent> _npcFactionMemberQuery;
    private EntityQuery<FactionExceptionComponent> _factionExceptionQuery;
    private EntityQuery<StealthComponent> _stealthQuery;
    private EntityQuery<OpenableComponent> _openableQuery;
    private EntityQuery<DrinkableThroughLidComponent> _drinkableThroughLidQuery;

    private ObjectPool<HashSet<EntityUid>> _entPool =
        new DefaultObjectPool<HashSet<EntityUid>>(new SetPolicy<EntityUid>(), 256);

    // Temporary caches.
    private List<EntityUid> _entityList = new();
    private List<Type> _compTypes = new();
    private HashSet<Entity<NpcFactionMemberComponent>> _factionLookup = new();
    private readonly Dictionary<Type, IComponentLookup> _componentLookups = new();
    private readonly Queue<ReagentQuantity> _reagentQueue = new();
    private readonly HashSet<ReagentPrototype> _checkedReagents = new();
    private readonly Dictionary<ProtoId<UtilityCurvePresetPrototype>, IUtilityCurve> _curvePresetCache = new();

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        _puddleQuery = GetEntityQuery<PuddleComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();
        _damageableQuery = GetEntityQuery<DamageableComponent>();
        _mobThresholdsQuery = GetEntityQuery<MobThresholdsComponent>();
        _hungerQuery = GetEntityQuery<HungerComponent>();
        _thirstQuery = GetEntityQuery<ThirstComponent>();
        _badFoodQuery = GetEntityQuery<BadFoodComponent>();
        _badDrinkQuery = GetEntityQuery<BadDrinkComponent>();
        _ignoreBadFoodQuery = GetEntityQuery<IgnoreBadFoodComponent>();
        _meleeWeaponQuery = GetEntityQuery<MeleeWeaponComponent>();
        _foldableQuery = GetEntityQuery<FoldableComponent>();
        _flammableQuery = GetEntityQuery<FlammableComponent>();
        _stunnedQuery = GetEntityQuery<StunnedComponent>();
        _temperatureQuery = GetEntityQuery<TemperatureComponent>();
        _gunQuery = GetEntityQuery<GunComponent>();
        _wieldableQuery = GetEntityQuery<WieldableComponent>();
        _gunRequiresWieldQuery = GetEntityQuery<GunRequiresWieldComponent>();
        _turretTargetSettingsQuery = GetEntityQuery<TurretTargetSettingsComponent>();
        _entityStorageQuery = GetEntityQuery<EntityStorageComponent>();
        _ballisticAmmoProviderQuery = GetEntityQuery<BallisticAmmoProviderComponent>();
        _edibleQuery = GetEntityQuery<EdibleComponent>();
        _npcFactionMemberQuery = GetEntityQuery<NpcFactionMemberComponent>();
        _factionExceptionQuery = GetEntityQuery<FactionExceptionComponent>();
        _stealthQuery = GetEntityQuery<StealthComponent>();
        _openableQuery = GetEntityQuery<OpenableComponent>();
        _drinkableThroughLidQuery = GetEntityQuery<DrinkableThroughLidComponent>();
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        _curvePresetCache.Clear();
    }

    /// <summary>
    /// Runs the UtilityQueryPrototype and returns the best-matching entities.
    /// </summary>
    /// <param name="bestOnly">Should we only return the entity with the best score.</param>
    public UtilityResult GetEntities(
        NPCBlackboard blackboard,
        string proto,
        bool bestOnly = true)
    {
        // TODO: PickHostilesop or whatever needs to juse be UtilityQueryOperator

        RunQuery(blackboard, proto, bestOnly, highestOnly: false, out var result, out _);
        return result;
    }

    /// <summary>
    /// Runs the UtilityQueryPrototype and returns only the best-matching entity without allocating a result dictionary.
    /// </summary>
    public EntityUid GetHighestEntity(NPCBlackboard blackboard, string proto)
    {
        RunQuery(blackboard, proto, bestOnly: true, highestOnly: true, out _, out var highest);
        return highest;
    }

    private void RunQuery(
        NPCBlackboard blackboard,
        string proto,
        bool bestOnly,
        bool highestOnly,
        out UtilityResult result,
        out EntityUid highest)
    {
        highest = EntityUid.Invalid;

        var weh = _proto.Index<UtilityQueryPrototype>(proto);
        var ents = _entPool.Get();
        var ctx = new QueryContext(this, blackboard);

        foreach (var query in weh.Query)
        {
            switch (query)
            {
                case UtilityQueryFilter filter:
                    Filter(ref ctx, ents, filter);
                    break;
                default:
                    Add(ref ctx, ents, query);
                    break;
            }
        }

        if (ents.Count == 0)
        {
            _entPool.Return(ents);
            result = UtilityResult.Empty;
            return;
        }

        var considerations = weh.Considerations;
        var invConsiderations = considerations.Count > 0 ? 1f / considerations.Count : 1f;
        Dictionary<EntityUid, float>? results = null;
        var highestEntity = EntityUid.Invalid;
        var highestScore = 0f;
        var resultCount = 0;
        // Pirate: all candidates in this query have the same consumer.
        List<Entity<MetabolizerComponent, OrganComponent>>? metabolizers = null;

        foreach (var ent in ents)
        {
            if (resultCount > weh.Limit)
                break;

            var score = 1f;

            foreach (var con in considerations)
            {
                var conScore = GetScore(ref ctx, ent, con, ref metabolizers);
                var curve = con.Curve;
                var curveScore = GetScore(curve, conScore);

                var adjusted = GetAdjustedScore(curveScore, invConsiderations);
                score *= adjusted;

                // If the score is too low OR we only care about best entity then early out.
                // Due to the adjusted score only being able to decrease it can never exceed the highest from here.
                if (score <= 0f || bestOnly && score <= highestScore)
                {
                    break;
                }
            }

            if (score <= 0f)
                continue;

            if (score > highestScore)
            {
                highestScore = score;
                highestEntity = ent;
            }

            if (!highestOnly)
            {
                results ??= new Dictionary<EntityUid, float>(bestOnly ? 4 : 0);
                results.Add(ent, score);
            }

            resultCount++;
        }

        if (!highestOnly)
        {
            result = results == null
                ? UtilityResult.Empty
                : new UtilityResult(results);
        }
        else
        {
            result = UtilityResult.Empty;
            highest = highestEntity;
        }

        blackboard.Remove<EntityUid>(NPCBlackboard.UtilityTarget);
        _entPool.Return(ents);
    }

    private float GetScore(IUtilityCurve curve, float conScore)
    {
        switch (curve)
        {
            case BoolCurve:
                return conScore > 0f ? 1f : 0f;
            case InverseBoolCurve:
                return conScore.Equals(0f) ? 1f : 0f;
            case PresetCurve presetCurve:
                return GetScore(ResolveCurvePreset(presetCurve.Preset), conScore);
            case QuadraticCurve quadraticCurve:
            {
                // Pirate: TargetDistance is linear and evaluated for each candidate.
                var x = conScore - quadraticCurve.XOffset;
                var power = quadraticCurve.Exponent == 1f ? x : MathF.Pow(x, quadraticCurve.Exponent);
                return Math.Clamp(quadraticCurve.Slope * power + quadraticCurve.YOffset, 0f, 1f);
            }
            default:
                throw new NotImplementedException();
        }
    }

    private IUtilityCurve ResolveCurvePreset(ProtoId<UtilityCurvePresetPrototype> preset)
    {
        if (_curvePresetCache.TryGetValue(preset, out var curve))
            return curve;

        curve = _proto.Index<UtilityCurvePresetPrototype>(preset).Curve;
        _curvePresetCache[preset] = curve;
        return curve;
    }

    private float GetScore(
        ref QueryContext ctx,
        EntityUid targetUid,
        UtilityConsideration consideration,
        ref List<Entity<MetabolizerComponent, OrganComponent>>? metabolizers)
    {
        var owner = ctx.Owner;
        switch (consideration)
        {
            case FoodValueCon:
            {
                var avoidBadFood = ctx.OwnerAvoidBadFood;

                // only eat when hungry or if it will eat anything
                if (avoidBadFood)
                {
                    var hunger = ctx.OwnerHunger;
                    if (hunger != null && hunger.CurrentThreshold > HungerThreshold.Okay)
                        return 0f;

                    // no mouse don't eat the uranium-235
                    if (_badFoodQuery.HasComponent(targetUid)) // Goobstation edit
                        return 0f;
                }

                // CanConsume cancels for closed openables (after building a local popup string).
                if (_openableQuery.TryGetComponent(targetUid, out var openable) &&
                    !openable.Opened &&
                    !_drinkableThroughLidQuery.HasComponent(targetUid))
                    return 0f;

                // do we have a mouth available? Is the food item opened?
                if (!_ingestion.CanConsume(owner, targetUid))
                    return 0f;

                var foodUtility = TotalFoodUtilityConditioned(targetUid, owner, ref metabolizers); // Pirate
                if (avoidBadFood && foodUtility.IsToxic) // Goobstation edit
                    return 0f;

                var nutrition = foodUtility.TotalNutrition; // Goobstation edit
                if (nutrition <= 0.0f)
                    return 0f;

                return 1f;
            }
            case DrinkValueCon:
            {
                // only drink when thirsty
                var thirst = ctx.OwnerThirst;
                if (thirst != null && thirst.CurrentThirstThreshold > ThirstThreshold.Okay)
                    return 0f;

                // no janicow don't drink the blood puddle
                if (_badDrinkQuery.HasComponent(targetUid)) // Goobstation edit
                    return 0f;

                // can't drink closed drinks and can't drink with a mask on...
                if (_openableQuery.TryGetComponent(targetUid, out var openable) &&
                    !openable.Opened &&
                    !_drinkableThroughLidQuery.HasComponent(targetUid))
                    return 0f;

                if (!_ingestion.CanConsume(owner, targetUid))
                    return 0f;

                var drinkUtility = TotalFoodUtilityConditioned(targetUid, owner, ref metabolizers); // Pirate
                if (drinkUtility.IsToxic) // Goobstation edit
                    return 0f;

                // needs to have something that will satiate thirst, mice wont try to drink 100% pure mutagen.
                // We don't check if the solution is metabolizable cause all drinks should be currently.
                // If that changes then simply use the other overflow.
                var hydration = drinkUtility.TotalHydration; // Goobstation edit
                if (hydration <= 1.0f)
                    return 0f;

                return 1f;
            }
            case OrderedTargetCon:
            {
                if (!ctx.TryGetOrderedTarget(out var orderedTarget))
                    return 0f;

                if (targetUid != orderedTarget)
                    return 0f;

                return 1f;
            }
            case TargetAccessibleCon:
            {
                if (_container.TryGetContainingContainer(targetUid, out var container))
                {
                    if (container.Owner == owner)
                        return 0f;

                    if (_entityStorageQuery.TryGetComponent(container.Owner, out var storageComponent))
                    {
                        if (storageComponent is { Open: false } && _weldable.IsWelded(container.Owner))
                        {
                            return 0.0f;
                        }
                    }
                    else
                    {
                        // If we're in a container (e.g. held or whatever) then we probably can't get it. Only exception
                        // Is a locker / crate
                        // TODO: Some mobs can break it so consider that.
                        return 0.0f;
                    }
                }

                // TODO: Pathfind there, though probably do it in a separate con.
                return 1f;
            }
            case TargetAmmoMatchesCon:
            {
                var heldGun = ctx.HeldGun;
                if (heldGun == null)
                    return 0f;

                if (_whitelistSystem.IsWhitelistFailOrNull(heldGun.Whitelist, targetUid))
                {
                    return 0f;
                }

                return 1f;
            }
            case TargetDistanceCon:
            {
                var radius = ctx.VisionRadius;

                if (!TryGetDistance(ref ctx, targetUid, out var distance))
                {
                    return 0f;
                }

                return Math.Clamp(distance / radius, 0f, 1f);
            }
            case TargetRequiresWieldAndCanWieldCon: // Goobstation
            {
                if (!_gunRequiresWieldQuery.HasComponent(targetUid) ||
                    !_wieldableQuery.TryGetComponent(targetUid, out var wieldable))
                    return 1f;

                if (!_wieldable.CanWield(targetUid, wieldable, owner, true, false))
                    return 0f;

                var beforeWieldEv = new WieldAttemptEvent(owner, targetUid);
                RaiseLocalEvent(targetUid, ref beforeWieldEv);

                return beforeWieldEv.Cancelled ? 0f : 1f;
            }
            case TargetAmmoCon:
            {
                if (!_gunQuery.HasComponent(targetUid))
                    return 0f;

                var ev = new GetAmmoCountEvent();
                RaiseLocalEvent(targetUid, ref ev);

                if (ev.Count == 0)
                    return 0f;

                // Wat
                if (ev.Capacity == 0)
                    return 1f;

                return (float) ev.Count / ev.Capacity;
            }
            case TargetHealthCon con:
            {
                if (!_damageableQuery.TryGetComponent(targetUid, out var damage))
                    return 0f;
                // Goobstation
                if (!_mobThresholdsQuery.TryGetComponent(targetUid, out var thresholds))
                    return 1f; // a bit of a hack but works
                if (con.TargetState != MobState.Invalid && _thresholdSystem.TryGetPercentageForState(targetUid,
                        con.TargetState,
                        damage.TotalDamage,
                        out var percentage,
                        thresholds))
                    return Math.Clamp((float) (1 - percentage), 0f, 1f);
                if (_thresholdSystem.TryGetIncapPercentage(targetUid, damage.TotalDamage, out var incapPercentage))
                    return Math.Clamp((float) (1 - incapPercentage), 0f, 1f);
                return 0f;
            }
            case TargetInLOSCon:
            {
                var radius = ctx.VisionRadius;

                return _examine.InRangeUnOccluded(owner, targetUid, radius + 0.5f, null) ? 1f : 0f;
            }
            case TargetInLOSOrCurrentCon:
            {
                var radius = ctx.VisionRadius;
                const float bufferRange = 0.5f;

                if (ctx.TryGetCurrentTarget(out var currentTarget) &&
                    currentTarget == targetUid &&
                    TryGetDistance(ref ctx, targetUid, out var distance) &&
                    distance <= radius + bufferRange)
                {
                    return 1f;
                }

                return _examine.InRangeUnOccluded(owner, targetUid, radius + bufferRange, null) ? 1f : 0f;
            }
            case TargetIsAliveCon:
            {
                return _mobState.IsAlive(targetUid) ? 1f : 0f;
            }
            case TargetIsCritCon:
            {
                return _mobState.IsCritical(targetUid) ? 1f : 0f;
            }
            case TargetIsDeadCon:
            {
                return _mobState.IsDead(targetUid) ? 1f : 0f;
            }
            case TargetMeleeCon:
            {
                if (_meleeWeaponQuery.TryGetComponent(targetUid, out var melee) &&
                    (!_foldableQuery.TryGetComponent(targetUid, out var foldable) || foldable.IsFolded)) // Goobstation
                {
                    return melee.Damage.GetTotal().Float() * melee.AttackRate / 100f;
                }

                return 0f;
            }
            case TargetOnFireCon:
            {
                if (_flammableQuery.TryGetComponent(targetUid, out var fire) && fire.OnFire)
                    return 1f;
                return 0f;
            }
            case TargetIsStunnedCon:
            {
                return _stunnedQuery.HasComponent(targetUid) ? 1f : 0f;
            }
            case TurretTargetingCon:
            {
                var turretTargetSettings = ctx.OwnerTurretSettings;
                if (turretTargetSettings == null ||
                    _turretTargetSettings.EntityIsTargetForTurret((owner, turretTargetSettings), targetUid))
                    return 1f;

                return 0f;
            }
            case TargetLowTempCon con:
            {
                if (!_temperatureQuery.TryGetComponent(targetUid, out var temperature))
                    return 0f;

                return temperature.CurrentTemperature <= con.MinTemp ? 1f : 0f;
            }
            default:
                return GetExternalScore(ctx.Blackboard, owner, targetUid, consideration); // Goob
        }
    }

    private bool TryGetDistance(ref QueryContext ctx, EntityUid targetUid, out float distance)
    {
        var ownerXform = ctx.OwnerXform;
        if (ownerXform == null || !_xformQuery.TryGetComponent(targetUid, out var targetXform))
        {
            distance = 0f;
            return false;
        }

        if (targetXform.ParentUid == ownerXform.ParentUid)
        {
            distance = Vector2.Distance(targetXform.LocalPosition, ownerXform.LocalPosition);
            return true;
        }

        return targetXform.Coordinates.TryDistance(EntityManager,
            _transform,
            ownerXform.Coordinates,
            out distance);
    }

    private float GetAdjustedScore(float score, float invConsiderations)
    {
        /*
         * Now using the geometric mean
         * for n scores you take the n-th root of the scores multiplied
         * e.g. a, b, c scores you take Math.Pow(a * b * c, 1/3)
         * To get the ACTUAL geometric mean at any one stage you'd need to divide by the running consideration count
         * however, the downside to this is it will fluctuate up and down over time.
         * For our purposes if we go below the minimum threshold we want to cut it off, thus we take a
         * "running geometric mean" which can only ever go down (and by the final value will equal the actual geometric mean).
         */

        if (score <= 0f)
            return 0f;
        if (score >= 1f)
            return 1f;

        var adjusted = MathF.Pow(score, invConsiderations);
        return Math.Clamp(adjusted, 0f, 1f);
    }

    private void Add(ref QueryContext ctx, HashSet<EntityUid> entities, UtilityQuery query)
    {
        var owner = ctx.Owner;
        var vision = ctx.VisionRadius;

        switch (query)
        {
            case ComponentQuery compQuery:
            {
                if (compQuery.Components.Count == 0)
                    return;

                var mapPos = ctx.OwnerMapPos;
                _compTypes.Clear();
                Type? compZeroType = null;

                foreach (var compType in compQuery.Components.Values)
                {
                    var type = compType.Component.GetType();
                    if (compZeroType == null)
                    {
                        compZeroType = type;
                        continue;
                    }

                    _compTypes.Add(type);
                }

                if (compZeroType == null)
                    return;

                var lookup = GetComponentLookup(compZeroType);
                lookup.Query(_lookup, mapPos, vision);
                lookup.AddMatches(this, owner, _compTypes, entities);

                break;
            }
            case InventoryQuery:
            {
                if (!_inventory.TryGetContainerSlotEnumerator(owner, out var enumerator))
                    break;

                while (enumerator.MoveNext(out var slot))
                {
                    foreach (var child in slot.ContainedEntities)
                    {
                        RecursiveAdd(child, entities);
                    }
                }

                break;
            }
            case NearbyHostilesQuery:
            {
                AddNearbyHostiles(ref ctx, entities);
                break;
            }
            default:
                throw new NotImplementedException();
        }
    }

    private IComponentLookup GetComponentLookup(Type componentType)
    {
        if (_componentLookups.TryGetValue(componentType, out var lookup))
            return lookup;

        var lookupType = typeof(ComponentLookup<>).MakeGenericType(componentType);
        lookup = (IComponentLookup) Activator.CreateInstance(lookupType, nonPublic: true)!;
        _componentLookups.Add(componentType, lookup);
        return lookup;
    }

    private bool HasComponentType(EntityUid uid, Type type)
    {
        return HasComp(uid, type);
    }

    private interface IComponentLookup
    {
        void Query(EntityLookupSystem lookup, MapCoordinates coordinates, float range);
        void AddMatches(NPCUtilitySystem system, EntityUid owner, List<Type> otherTypes, HashSet<EntityUid> entities);
    }

    private sealed class ComponentLookup<T> : IComponentLookup where T : IComponent
    {
        private readonly HashSet<Entity<T>> _entities = new();

        public void Query(EntityLookupSystem lookup, MapCoordinates coordinates, float range)
        {
            _entities.Clear();
            lookup.GetEntitiesInRange(coordinates, range, _entities, LookupFlags.All);
        }

        public void AddMatches(NPCUtilitySystem system, EntityUid owner, List<Type> otherTypes, HashSet<EntityUid> entities)
        {
            foreach (var comp in _entities)
            {
                var ent = comp.Owner;
                if (ent == owner)
                    continue;

                var othersFound = true;
                foreach (var compOther in otherTypes)
                {
                    if (!system.HasComponentType(ent, compOther))
                    {
                        othersFound = false;
                        break;
                    }
                }

                if (!othersFound)
                    continue;

                entities.Add(ent);
            }
        }
    }

    private void AddNearbyHostiles(ref QueryContext ctx, HashSet<EntityUid> entities)
    {
        var owner = ctx.Owner;
        if (!_npcFactionMemberQuery.TryGetComponent(owner, out var ownerFaction))
            return;

        var mapPos = ctx.OwnerMapPos;
        var vision = ctx.VisionRadius;

        _factionLookup.Clear();
        _lookup.GetEntitiesInRange(mapPos, vision, _factionLookup, LookupFlags.Uncontained);

        var ownerHostileFactions = ownerFaction.HostileFactions;
        var ownerFactions = ownerFaction.Factions;
        var ownerFriendlyFactions = ownerFaction.FriendlyFactions;

        _factionExceptionQuery.TryGetComponent(owner, out var exception);
        var ignored = exception?.Ignored;
        var explicitHostiles = exception?.Hostiles;

        foreach (var ent in _factionLookup)
        {
            var target = ent.Owner;
            if (target == owner)
                continue;

            var targetFactions = ent.Comp.Factions;
            if (!ownerHostileFactions.Overlaps(targetFactions))
                continue;

            // ignore mobs that have both hostile faction and the same faction,
            // otherwise having multiple factions is strictly negative
            if (ownerFactions.Overlaps(targetFactions) ||
                ownerFriendlyFactions.Overlaps(targetFactions))
            {
                continue;
            }

            if (ignored != null && ignored.Contains(target))
                continue;

            if (_stealthQuery.TryGetComponent(target, out var stealth) && stealth.Enabled)
                continue;

            entities.Add(target);
        }

        if (explicitHostiles == null)
            return;

        foreach (var target in explicitHostiles)
        {
            if (ignored != null && ignored.Contains(target))
                continue;

            if (_stealthQuery.TryGetComponent(target, out var stealth) && stealth.Enabled)
                continue;

            entities.Add(target);
        }
    }

    private void RecursiveAdd(EntityUid uid, HashSet<EntityUid> entities)
    {
        // TODO: Probably need a recursive struct enumerator on engine.
        var xform = _xformQuery.GetComponent(uid);
        var enumerator = xform.ChildEnumerator;
        entities.Add(uid);

        while (enumerator.MoveNext(out var child))
        {
            RecursiveAdd(child, entities);
        }
    }

    private void Filter(ref QueryContext ctx, HashSet<EntityUid> entities, UtilityQueryFilter filter)
    {
        switch (filter)
        {
            case ComponentFilter compFilter:
            {
                _entityList.Clear();
                _compTypes.Clear();

                foreach (var comp in compFilter.Components)
                {
                    _compTypes.Add(comp.Value.Component.GetType());
                }

                foreach (var ent in entities)
                {
                    foreach (var compType in _compTypes)
                    {
                        var hasComp = HasComp(ent, compType) ^ compFilter.Invert; // Goob edit
                        if (!compFilter.RetainWithComp == hasComp)
                        {
                            _entityList.Add(ent);
                            break;
                        }
                    }
                }

                foreach (var ent in _entityList)
                {
                    entities.Remove(ent);
                }

                break;
            }
            case RemoveAnchoredFilter:
            {
                _entityList.Clear();

                foreach (var ent in entities)
                {
                    if (!_xformQuery.TryGetComponent(ent, out var xform))
                        continue;

                    if (xform.Anchored)
                        _entityList.Add(ent);
                }

                foreach (var ent in _entityList)
                {
                    entities.Remove(ent);
                }

                break;
            }
            case PuddleFilter:
            {
                _entityList.Clear();

                foreach (var ent in entities)
                {
                    if (!_puddleQuery.TryGetComponent(ent, out var puddleComp) ||
                        !_solutions.TryGetSolution(ent, puddleComp.SolutionName, out _, out var sol) ||
                        _puddle.CanFullyEvaporate(sol))
                    {
                        _entityList.Add(ent);
                    }
                }

                foreach (var ent in _entityList)
                {
                    entities.Remove(ent);
                }

                break;
            }
            default:
                throw new NotImplementedException();
        }
    }

    // Goobstation start
    /// <summary>
    /// Gets the total metabolizable nutrition, hydration and toxicity from an ingested entity recursively, may return lesser numbers with cyclic metabolism graphs.
    /// </summary>
    /// <param name="consumer">The consumer entity</param>
    /// <param name="ingestable">The consumed entity</param>
    /// <param name="metabolizers">The consumer's organs, resolved once per utility query.</param>
    /// <returns>The amount of nutrition the consumable is worth</returns>
    private FoodUtilityParams TotalFoodUtilityConditioned(
        EntityUid ingestable,
        EntityUid consumer,
        ref List<Entity<MetabolizerComponent, OrganComponent>>? metabolizers)
    {
        var utilityParams = new FoodUtilityParams(0f, 0f, false);
        if (!_edibleQuery.TryGetComponent(ingestable, out var edible))
            return utilityParams;

        if (!_solutions.TryGetSolution(ingestable, edible.Solution, out var solutionComp, out var solution))
            return utilityParams;

        _reagentQueue.Clear();
        _checkedReagents.Clear();

        if (solution.Contents.Count == 0)
            return utilityParams;

        foreach (var quantity in solution.Contents)
            _reagentQueue.Enqueue(quantity);

        while (_reagentQueue.Count > 0) // Pirate: performance
        {
            var quantity = _reagentQueue.Dequeue();
            var reagent = _proto.Index<ReagentPrototype>(quantity.Reagent.Prototype);

            if (!_checkedReagents.Add(reagent))
                continue;

            if (reagent.Metabolisms == null)
                continue;

            foreach (var (metabolism, entry) in reagent.Metabolisms)
            {
                #region Pirate: performance
                // The metabolizing organ depends only on the metabolism group, so find it once for all conditional effects.
                Entity<MetabolizerComponent>? metabolizingOrgan = null;
                var organResolved = false;
                #endregion

                foreach (var effect in entry.Effects)
                {
                    if (effect.Conditions != null && solutionComp != null)
                    {
                        if (!organResolved)
                        {
                            metabolizers ??= _body.GetBodyOrganEntityComps<MetabolizerComponent>(consumer);
                            foreach (var met in metabolizers)
                            {
                                if (!HasMetabolismGroup(met.Comp1, metabolism))
                                    continue;

                                metabolizingOrgan = met;
                                break;
                            }

                            organResolved = true;
                        }

                        if (metabolizingOrgan != null &&
                            !_metabolizer.CanMetabolizeEffect(consumer, metabolizingOrgan.Value, solutionComp.Value, effect.Conditions))
                            continue;
                    }

                    switch (effect)
                    {
                        case SatiateHunger hunger:
                            utilityParams.TotalNutrition += hunger.Factor * quantity.Quantity.Float();
                            break;
                        case SatiateThirst thirst:
                            utilityParams.TotalHydration += thirst.Factor * quantity.Quantity.Float();
                            break;
                        case HealthChange damage
                            when damage.Damage.AnyPositive():
                            utilityParams.IsToxic = true;
                            break;
                        case AdjustReagent newReagent
                            when newReagent.Amount > FixedPoint2.Zero:
                            _reagentQueue.Enqueue(new ReagentQuantity(newReagent.Reagent,
                                quantity.Quantity * (newReagent.Amount / entry.MetabolismRate)));
                            break;
                    }
                }
            }
        }

        return utilityParams;
    } // Goobstation end

    #region Pirate: performance
    private static bool HasMetabolismGroup(MetabolizerComponent metabolizer, ProtoId<Content.Shared.Body.Prototypes.MetabolismGroupPrototype> group)
    {
        if (metabolizer.MetabolismGroups == null)
            return false;

        foreach (var entry in metabolizer.MetabolismGroups)
        {
            if (entry.Id == group)
                return true;
        }

        return false;
    }
    #endregion

    /// <summary>
    /// Per-query cache of owner and query invariants.
    /// </summary>
    private ref struct QueryContext
    {
        private readonly NPCUtilitySystem _system;
        private readonly NPCBlackboard _blackboard;
        private EntityUid _owner;
        private bool _ownerResolved;
        private TransformComponent? _ownerXform;
        private bool _ownerXformResolved;
        private MapCoordinates _ownerMapPos;
        private bool _ownerMapPosResolved;
        private float _visionRadius;
        private bool _visionRadiusResolved;
        private EntityUid _currentTarget;
        private bool _hasCurrentTarget;
        private bool _currentTargetResolved;
        private EntityUid _orderedTarget;
        private bool _hasOrderedTarget;
        private bool _orderedTargetResolved;
        private BallisticAmmoProviderComponent? _heldGun;
        private bool _heldGunResolved;
        private bool _avoidBadFood;
        private bool _avoidBadFoodResolved;
        private HungerComponent? _hunger;
        private bool _hungerResolved;
        private ThirstComponent? _thirst;
        private bool _thirstResolved;
        private TurretTargetSettingsComponent? _turretSettings;
        private bool _turretSettingsResolved;

        public QueryContext(NPCUtilitySystem system, NPCBlackboard blackboard)
        {
            _system = system;
            _blackboard = blackboard;
            _owner = default;
            _ownerResolved = false;
            _ownerXform = null;
            _ownerXformResolved = false;
            _ownerMapPos = default;
            _ownerMapPosResolved = false;
            _visionRadius = 0f;
            _visionRadiusResolved = false;
            _currentTarget = default;
            _hasCurrentTarget = false;
            _currentTargetResolved = false;
            _orderedTarget = default;
            _hasOrderedTarget = false;
            _orderedTargetResolved = false;
            _heldGun = null;
            _heldGunResolved = false;
            _avoidBadFood = false;
            _avoidBadFoodResolved = false;
            _hunger = null;
            _hungerResolved = false;
            _thirst = null;
            _thirstResolved = false;
            _turretSettings = null;
            _turretSettingsResolved = false;
        }

        public NPCBlackboard Blackboard => _blackboard;

        public EntityUid Owner
        {
            get
            {
                if (!_ownerResolved)
                {
                    _owner = _blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
                    _ownerResolved = true;
                }

                return _owner;
            }
        }

        public TransformComponent? OwnerXform
        {
            get
            {
                if (!_ownerXformResolved)
                {
                    _system._xformQuery.TryGetComponent(Owner, out _ownerXform);
                    _ownerXformResolved = true;
                }

                return _ownerXform;
            }
        }

        public MapCoordinates OwnerMapPos
        {
            get
            {
                if (!_ownerMapPosResolved)
                {
                    _ownerMapPos = _system._transform.GetMapCoordinates(Owner, xform: OwnerXform);
                    _ownerMapPosResolved = true;
                }

                return _ownerMapPos;
            }
        }

        public float VisionRadius
        {
            get
            {
                if (!_visionRadiusResolved)
                {
                    _visionRadius = _blackboard.GetValueOrDefault<float>(
                        _blackboard.GetVisionRadiusKey(_system.EntityManager),
                        _system.EntityManager);
                    _visionRadiusResolved = true;
                }

                return _visionRadius;
            }
        }

        public bool TryGetCurrentTarget(out EntityUid target)
        {
            if (!_currentTargetResolved)
            {
                _hasCurrentTarget = _blackboard.TryGetValue<EntityUid>("Target", out var currentTarget, _system.EntityManager);
                _currentTarget = _hasCurrentTarget ? currentTarget : default;
                _currentTargetResolved = true;
            }

            target = _currentTarget;
            return _hasCurrentTarget;
        }

        public bool TryGetOrderedTarget(out EntityUid target)
        {
            if (!_orderedTargetResolved)
            {
                _hasOrderedTarget = _blackboard.TryGetValue<EntityUid>(NPCBlackboard.CurrentOrderedTarget, out var orderedTarget, _system.EntityManager);
                _orderedTarget = _hasOrderedTarget ? orderedTarget : default;
                _orderedTargetResolved = true;
            }

            target = _orderedTarget;
            return _hasOrderedTarget;
        }

        public BallisticAmmoProviderComponent? HeldGun
        {
            get
            {
                if (!_heldGunResolved)
                {
                    _heldGun = null;
                    if (_blackboard.TryGetValue(NPCBlackboard.ActiveHand, out string? activeHand, _system.EntityManager) &&
                        _system._hands.TryGetHeldItem(Owner, activeHand, out var heldEntity) &&
                        _system._ballisticAmmoProviderQuery.TryGetComponent(heldEntity, out var heldGun))
                    {
                        _heldGun = heldGun;
                    }

                    _heldGunResolved = true;
                }

                return _heldGun;
            }
        }

        public bool OwnerAvoidBadFood
        {
            get
            {
                if (!_avoidBadFoodResolved)
                {
                    _avoidBadFood = !_system._ignoreBadFoodQuery.HasComponent(Owner);
                    _avoidBadFoodResolved = true;
                }

                return _avoidBadFood;
            }
        }

        public HungerComponent? OwnerHunger
        {
            get
            {
                if (!_hungerResolved)
                {
                    _system._hungerQuery.TryGetComponent(Owner, out _hunger);
                    _hungerResolved = true;
                }

                return _hunger;
            }
        }

        public ThirstComponent? OwnerThirst
        {
            get
            {
                if (!_thirstResolved)
                {
                    _system._thirstQuery.TryGetComponent(Owner, out _thirst);
                    _thirstResolved = true;
                }

                return _thirst;
            }
        }

        public TurretTargetSettingsComponent? OwnerTurretSettings
        {
            get
            {
                if (!_turretSettingsResolved)
                {
                    _system._turretTargetSettingsQuery.TryGetComponent(Owner, out _turretSettings);
                    _turretSettingsResolved = true;
                }

                return _turretSettings;
            }
        }
    }
}

public readonly record struct UtilityResult(Dictionary<EntityUid, float> Entities)
{
    public static readonly UtilityResult Empty = new(new Dictionary<EntityUid, float>());

    public readonly Dictionary<EntityUid, float> Entities = Entities;

    /// <summary>
    /// Returns the entity with the highest score.
    /// </summary>
    public EntityUid GetHighest()
    {
        if (Entities.Count == 0)
            return EntityUid.Invalid;

        var highest = EntityUid.Invalid;
        var highestScore = float.NegativeInfinity;

        foreach (var (uid, score) in Entities)
        {
            if (score > highestScore)
            {
                highestScore = score;
                highest = uid;
            }
        }

        return highest;
    }

    /// <summary>
    /// Returns the entity with the lowest score. This does not consider entities with a 0 (invalid) score.
    /// </summary>
    public EntityUid GetLowest()
    {
        if (Entities.Count == 0)
            return EntityUid.Invalid;

        var lowest = EntityUid.Invalid;
        var lowestScore = float.PositiveInfinity;

        foreach (var (uid, score) in Entities)
        {
            if (score < lowestScore)
            {
                lowestScore = score;
                lowest = uid;
            }
        }

        return lowest;
    }
}

public record struct FoodUtilityParams(float TotalNutrition, float TotalHydration, bool IsToxic); // Goobstation edit
