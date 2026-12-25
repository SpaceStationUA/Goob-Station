using Content.Server._Pirate.StationEvents.Events;
using Content.Server.Antag;
using Content.Shared.Anomaly.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Psionics.Glimmer;
using Robust.Shared.Timing;

namespace Content.Server.Psionics.Glimmer;

/// <summary>
/// Records per-source glimmer disturbance by listening to <see cref="GlimmerChangedLogEvent"/>,
/// so no glimmer source needs its own bookkeeping code.
/// The tracked amount decays toward zero over time.
/// </summary>
public sealed class GlimmerDisturbanceSystem : EntitySystem
{
    /// <summary>
    /// Decay rate per second (a in the decay model).
    /// </summary>
    private const double DecayRate = 0.00053365;

    /// <summary>
    /// Decay constant (b in the decay model).
    /// </summary>
    private const double DecayConstant = 0.01971225;

    /// <summary>
    /// The value the decay formula pulls toward, b / a.
    /// </summary>
    private const double DecayBias = DecayConstant / DecayRate;

    [Dependency] private readonly IGameTiming _timing = default!;
    private TimeSpan _nextCleanup;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GlimmerChangedLogEvent>(OnGlimmerChanged);
        SubscribeLocalEvent<AnomalyCoreSpawnedEvent>(OnAnomalyCoreSpawned);
        SubscribeLocalEvent<AfterAntagEntitySelectedEvent>(OnAntagEntitySelected);
        SubscribeLocalEvent<AfterAntagSpawnerCreatedEvent>(OnAntagSpawnerCreated);
        SubscribeLocalEvent<GameRuleStartedEvent>(OnRandomAnimationStarted, after: [typeof(RandomAnimationRule)]);
    }

    private void OnRandomAnimationStarted(ref GameRuleStartedEvent ev)
    {
        if (!TryComp<RandomAnimationRuleComponent>(ev.RuleEntity, out var animation) ||
            !HasComp<GlimmerEventComponent>(ev.RuleEntity))
            return;

        // Picked-up and expired items leave the animation list before the disturbance is distributed.
        foreach (var (item, _, _) in animation.Animated)
            RegisterAffected(ev.RuleEntity, item);
    }

    private void OnAntagSpawnerCreated(ref AfterAntagSpawnerCreatedEvent ev)
    {
        if (!HasComp<GlimmerEventComponent>(ev.GameRule.Owner) || TerminatingOrDeleted(ev.Spawner))
            return;

        var affected = EnsureComp<GlimmerEventAffectedComponent>(ev.GameRule.Owner);
        affected.PendingSpawners.Add(ev.Spawner);
    }

    private void OnAntagEntitySelected(ref AfterAntagEntitySelectedEvent ev)
    {
        if (!HasComp<GlimmerEventComponent>(ev.GameRule.Owner) || TerminatingOrDeleted(ev.EntityUid))
            return;

        RegisterAffected(ev.GameRule.Owner, ev.EntityUid, ev.Spawner);
    }

    private void OnAnomalyCoreSpawned(ref AnomalyCoreSpawnedEvent ev)
    {
        if (!TryComp<GlimmerDisturbanceComponent>(ev.Anomaly, out var anomaly))
            return;

        AddDisturbance(ev.Core, GetCurrentAmount(anomaly));
        anomaly.Amount = 0;
    }

    private void OnGlimmerChanged(GlimmerChangedLogEvent ev)
    {
        // Passive decay and round restarts have no source.
        if (ev.Source is not { } source || !Exists(source) || Deleted(source))
            return;

        // Game rules (station events, storms) are not world objects, so they get no disturbance.
        if (HasComp<GameRuleComponent>(source))
            return;

        AddDisturbance(source, ev.Delta);
    }

    private void AddDisturbance(EntityUid source, double amount)
    {
        if (amount == 0)
            return;

        var disturbance = EnsureComp<GlimmerDisturbanceComponent>(source);
        disturbance.Amount = GetCurrentAmount(disturbance) + amount;
    }

    // Decay has a closed form. Advance only on reads, writes and periodic cleanup.
    internal double GetCurrentAmount(GlimmerDisturbanceComponent disturbance)
    {
        var now = _timing.CurTime;
        if (disturbance.LastUpdate == now)
            return disturbance.Amount;

        disturbance.Amount = Decay(disturbance.Amount, (now - disturbance.LastUpdate).TotalSeconds);
        disturbance.LastUpdate = now;
        return disturbance.Amount;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextCleanup)
            return;

        _nextCleanup = _timing.CurTime + TimeSpan.FromSeconds(2);
        var query = EntityQueryEnumerator<GlimmerDisturbanceComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (GetCurrentAmount(comp) == 0)
                RemCompDeferred<GlimmerDisturbanceComponent>(uid);
        }
    }

    /// <summary>
    /// Applies the decay to one value for the given number of seconds:
    /// sign(value) * max(0, (|value| + b/a) * exp(-a * seconds) - b/a).
    /// Negative values are kept and decay toward zero the same way.
    /// </summary>
    public static double Decay(double value, double seconds)
    {
        var sign = Math.Sign(value);
        if (sign == 0)
            return 0;

        var decayed = (Math.Abs(value) + DecayBias) * Math.Exp(-DecayRate * seconds) - DecayBias;
        return sign * Math.Max(0, decayed);
    }

    /// <summary>
    /// Marks an entity as affected by a glimmer event, so the event's disturbance goes to it.
    /// </summary>
    public void RegisterAffected(EntityUid rule, EntityUid entity, EntityUid? spawner = null)
    {
        var affected = EnsureComp<GlimmerEventAffectedComponent>(rule);
        var fromSpawner = spawner != null && affected.PendingSpawners.Remove(spawner.Value);
        var added = affected.Entities.Add(entity);

        if (affected.PendingAmount == 0)
            return;

        // Release only the share reserved for this spawner so earlier entities keep their single share
        // and later spawners keep theirs.
        if (fromSpawner)
        {
            if (!added)
                return;

            var remainingSpawners = CountValid(affected.PendingSpawners);
            var share = affected.PendingAmount / (1 + remainingSpawners);
            affected.PendingAmount = remainingSpawners == 0 ? 0 : affected.PendingAmount - share;

            AddDisturbance(entity, share);
            return;
        }

        // Some events end before their delayed spawns exist without pre-created spawners.
        var pending = affected.PendingAmount;
        affected.PendingAmount = 0;
        DistributeToAffected(rule, pending);
    }

    /// <summary>
    /// Splits a disturbance amount between the entities affected by a glimmer event.
    /// Deleted entities are skipped; if none remain, the amount is kept until one appears.
    /// </summary>
    public void DistributeToAffected(EntityUid rule, double amount)
    {
        var affected = EnsureComp<GlimmerEventAffectedComponent>(rule);
        var total = amount + affected.PendingAmount;
        affected.PendingAmount = 0;
        if (total == 0)
            return;

        var valid = GetValidEntities(affected.Entities);
        var pendingSpawners = CountValid(affected.PendingSpawners);
        var totalSlots = valid.Count + pendingSpawners;

        if (totalSlots == 0)
        {
            affected.PendingAmount = total;
            return;
        }

        var share = total / totalSlots;
        foreach (var ent in valid)
            AddDisturbance(ent, share);

        affected.PendingAmount = pendingSpawners == 0 ? 0 : share * pendingSpawners;
    }

    private List<EntityUid> GetValidEntities(HashSet<EntityUid> entities)
    {
        entities.RemoveWhere(ent => !Exists(ent) || Deleted(ent));
        return [.. entities];
    }

    private int CountValid(HashSet<EntityUid> entities)
    {
        entities.RemoveWhere(ent => !Exists(ent) || Deleted(ent));
        return entities.Count;
    }

    /// <summary>
    /// Gets the current decayed disturbance of an entity.
    /// </summary>
    public bool TryGetDisturbance(EntityUid uid, out double amount)
    {
        if (TryComp<GlimmerDisturbanceComponent>(uid, out var disturbance))
        {
            amount = GetCurrentAmount(disturbance);
            return amount != 0;
        }

        amount = 0;
        return false;
    }
}
