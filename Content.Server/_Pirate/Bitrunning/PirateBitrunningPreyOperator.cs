// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Content.Server.NPC;
using Content.Server.NPC.Components;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;
using Content.Server.NPC.Pathfinding;
using Content.Server.NPC.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Mobs.Systems;
using Robust.Shared.Map;
using Robust.Shared.Physics.Components;

namespace Content.Server.NPC.HTN.PrimitiveTasks.Operators;

/// <summary>
/// Pirate: moves an NPC away from the nearest living bitrunning combatant within FleeRadius,
/// regardless of factions. Used by hunted reindeer so they flee as soon as a player appears.
/// </summary>
public sealed partial class PirateBitrunningPreyOperator : HTNOperator, IHtnConditionalShutdown
{
    [Dependency] private readonly IEntityManager _entManager = default!;

    private NPCSteeringSystem _steering = default!;
    private PathfindingSystem _pathfind = default!;
    private SharedTransformSystem _transform = default!;
    private EntityLookupSystem _lookup = default!;
    private MobStateSystem _mobState = default!;

    private static readonly float[] FleeAngles =
        { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 120f, -120f, 150f, -150f, 180f };

    private const string FleePosKey = "PiratePreyFleeCoordinates";
    private const string ThreatKey = "PiratePreyThreat";

    [DataField("shutdownState")]
    public HTNPlanState ShutdownState { get; private set; } = HTNPlanState.TaskFinished;

    /// <summary>
    /// Combatants closer than this trigger fleeing.
    /// </summary>
    [DataField]
    public float FleeRadius = 6f;

    /// <summary>
    /// How far from the threat the flee destination is placed.
    /// </summary>
    [DataField]
    public float FleeDistance = 12f;

    /// <summary>
    /// Steering range at which the flee destination is considered reached.
    /// </summary>
    [DataField]
    public float ArrivalRange = 0.75f;

    [DataField]
    public string PathfindKey = NPCBlackboard.PathfindKey;

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _steering = sysManager.GetEntitySystem<NPCSteeringSystem>();
        _pathfind = sysManager.GetEntitySystem<PathfindingSystem>();
        _transform = sysManager.GetEntitySystem<SharedTransformSystem>();
        _lookup = sysManager.GetEntitySystem<EntityLookupSystem>();
        _mobState = sysManager.GetEntitySystem<MobStateSystem>();
    }

    public override async Task<(bool Valid, Dictionary<string, object>? Effects)> Plan(
        NPCBlackboard blackboard,
        CancellationToken cancelToken)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<TransformComponent>(owner, out _) ||
            !_entManager.HasComponent<PhysicsComponent>(owner))
            return (false, null);

        var ownerCoords = _transform.GetMoverCoordinates(owner);

        if (!TryFindThreat(owner, ownerCoords, out var threat, out var threatCoords))
            return (false, null);

        // Keep the active flee point while it is still useful. Constant replanning must not make prey jitter.
        if (blackboard.TryGetValue<EntityCoordinates>(FleePosKey, out var cachedPos, _entManager) &&
            blackboard.TryGetValue<EntityUid>(ThreatKey, out var cachedThreat, _entManager) &&
            cachedThreat == threat &&
            ownerCoords.TryDistance(_entManager, cachedPos, out var remaining) &&
            remaining > ArrivalRange + 0.5f)
        {
            return (true, new Dictionary<string, object>
            {
                { FleePosKey, cachedPos },
                { ThreatKey, threat },
            });
        }

        var flags = _pathfind.GetFlags(blackboard);

        foreach (var angle in FleeAngles)
        {
            if (cancelToken.IsCancellationRequested)
                return (false, null);

            var fleePos = ComputeFleePos(ownerCoords, threatCoords, angle);
            if (_pathfind.GetPoly(fleePos) == null)
                continue;

            var path = await _pathfind.GetPath(owner, ownerCoords, fleePos, ArrivalRange, cancelToken, flags);
            if (path.Result != PathResult.Path)
                continue;

            return (true, new Dictionary<string, object>
            {
                { FleePosKey, fleePos },
                { ThreatKey, threat },
                { PathfindKey, path },
                { NPCBlackboard.OwnerCoordinates, fleePos },
            });
        }

        // Last resort when every away direction is blocked: pick any reachable spot.
        var fallback = await _pathfind.GetRandomPath(owner, FleeDistance, cancelToken, flags: flags);
        if (fallback.Result != PathResult.Path || fallback.Path.Count == 0)
            return (false, null);

        var fallbackPos = fallback.Path[^1].Coordinates;
        return (true, new Dictionary<string, object>
        {
            { FleePosKey, fallbackPos },
            { ThreatKey, threat },
            { PathfindKey, fallback },
            { NPCBlackboard.OwnerCoordinates, fallbackPos },
        });
    }

    public override void Startup(NPCBlackboard blackboard)
    {
        base.Startup(blackboard);

        blackboard.Remove<EntityCoordinates>(NPCBlackboard.OwnerCoordinates);

        var uid = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        if (!blackboard.TryGetValue<EntityCoordinates>(FleePosKey, out var fleePos, _entManager))
            return;

        var comp = _steering.Register(uid, fleePos);
        comp.ArriveOnLineOfSight = false;
        comp.Range = ArrivalRange;

        if (!blackboard.TryGetValue<PathResultEvent>(PathfindKey, out var result, _entManager))
            return;

        var ownerMapCoords = _transform.ToMapCoordinates(_transform.GetMoverCoordinates(uid));
        var fleeMapCoords = _transform.ToMapCoordinates(fleePos);
        var path = result.Path;
        _steering.PrunePath(uid, ownerMapCoords, fleeMapCoords.Position - ownerMapCoords.Position, path);
        comp.CurrentPath = new Queue<PathPoly>(path);
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);
        if (!_entManager.TryGetComponent<NPCSteeringComponent>(owner, out var steering))
            return HTNOperatorStatus.Failed;

        if (!blackboard.TryGetValue<EntityUid>(ThreatKey, out var threat, _entManager) ||
            !IsValidThreat(threat))
            return HTNOperatorStatus.Finished;

        var ownerCoords = _transform.GetMoverCoordinates(owner);
        var threatCoords = _transform.GetMoverCoordinates(threat);

        if (!ownerCoords.TryDistance(_entManager, threatCoords, out var distance) ||
            distance >= FleeRadius)
            return HTNOperatorStatus.Finished;

        // Reached the old flee point (or lost the path) while the threat is still close: plan a new escape.
        return steering.Status switch
        {
            SteeringStatus.Moving => HTNOperatorStatus.Continuing,
            _ => HTNOperatorStatus.Failed,
        };
    }

    public void ConditionalShutdown(NPCBlackboard blackboard)
    {
        blackboard.Remove<PathResultEvent>(PathfindKey);
        blackboard.Remove<EntityCoordinates>(FleePosKey);
        blackboard.Remove<EntityUid>(ThreatKey);

        _steering.Unregister(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
    }

    private bool TryFindThreat(
        EntityUid owner,
        EntityCoordinates ownerCoords,
        out EntityUid threat,
        out EntityCoordinates threatCoords)
    {
        threat = EntityUid.Invalid;
        threatCoords = default;

        var ownerGrid = _transform.GetGrid(ownerCoords);
        if (ownerGrid == null)
            return false;

        var found = false;
        var bestDistance = float.MaxValue;

        foreach (var (candidate, _) in _lookup.GetEntitiesInRange<PirateBitrunningCombatantComponent>(
                     ownerCoords, FleeRadius, LookupFlags.Uncontained))
        {
            if (candidate == owner || !IsValidThreat(candidate))
                continue;

            var candidateCoords = _transform.GetMoverCoordinates(candidate);
            if (_transform.GetGrid(candidateCoords) != ownerGrid)
                continue;

            if (!ownerCoords.TryDistance(_entManager, candidateCoords, out var distance) ||
                distance > FleeRadius ||
                distance >= bestDistance)
                continue;

            bestDistance = distance;
            threat = candidate;
            threatCoords = candidateCoords;
            found = true;
        }

        return found;
    }

    private bool IsValidThreat(EntityUid threat)
    {
        if (!_entManager.EntityExists(threat))
            return false;

        if (!_mobState.IsAlive(threat))
            return false;

        return _entManager.HasComponent<PirateBitrunningCombatantComponent>(threat);
    }

    private EntityCoordinates ComputeFleePos(
        EntityCoordinates ownerPos,
        EntityCoordinates threatCoords,
        float angleDeg)
    {
        var away = ownerPos.Position - threatCoords.Position;

        if (away == Vector2.Zero)
            away = Vector2.UnitX;
        else
            away = away.Normalized();

        if (angleDeg != 0f)
        {
            var rad = MathHelper.DegreesToRadians(angleDeg);
            var cos = MathF.Cos(rad);
            var sin = MathF.Sin(rad);
            away = new Vector2(
                (away.X * cos) - (away.Y * sin),
                (away.X * sin) + (away.Y * cos));
        }

        return threatCoords.Offset(away * FleeDistance);
    }
}
