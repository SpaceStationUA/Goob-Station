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

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GlimmerChangedLogEvent>(OnGlimmerChanged);
        SubscribeLocalEvent<AnomalyCoreSpawnedEvent>(OnAnomalyCoreSpawned);
        SubscribeLocalEvent<AfterAntagEntitySelectedEvent>(OnAntagEntitySelected);
    }

    private void OnAntagEntitySelected(ref AfterAntagEntitySelectedEvent ev)
    {
        if (!HasComp<GlimmerEventComponent>(ev.GameRule.Owner) || TerminatingOrDeleted(ev.EntityUid))
            return;

        RegisterAffected(ev.GameRule.Owner, ev.EntityUid);
    }

    private void OnAnomalyCoreSpawned(AnomalyCoreSpawnedEvent ev)
    {
        if (!TryComp<GlimmerDisturbanceComponent>(ev.Anomaly, out var anomaly) || anomaly.Amount == 0)
            return;

        var core = EnsureComp<GlimmerDisturbanceComponent>(ev.Core);
        core.Amount += anomaly.Amount;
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

        var disturbance = EnsureComp<GlimmerDisturbanceComponent>(source);
        disturbance.Amount += ev.Delta;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<GlimmerDisturbanceComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.LastUpdate == TimeSpan.Zero)
            {
                comp.LastUpdate = curTime;
                continue;
            }

            var seconds = (curTime - comp.LastUpdate).TotalSeconds;
            if (seconds <= 0)
                continue;

            comp.LastUpdate = curTime;
            comp.Amount = Decay(comp.Amount, seconds);

            if (comp.Amount == 0)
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
    public void RegisterAffected(EntityUid rule, EntityUid entity)
    {
        var affected = EnsureComp<GlimmerEventAffectedComponent>(rule);
        affected.Entities.Add(entity);
    }

    /// <summary>
    /// Splits a disturbance amount between the entities affected by a glimmer event.
    /// Deleted entities are skipped; if none remain, nothing is added.
    /// </summary>
    public void DistributeToAffected(EntityUid rule, double amount)
    {
        if (amount == 0 || !TryComp<GlimmerEventAffectedComponent>(rule, out var affected))
            return;

        var valid = new List<EntityUid>();
        foreach (var ent in affected.Entities)
        {
            if (Exists(ent) && !Deleted(ent))
                valid.Add(ent);
        }

        if (valid.Count == 0)
            return;

        var share = amount / valid.Count;
        foreach (var ent in valid)
        {
            var disturbance = EnsureComp<GlimmerDisturbanceComponent>(ent);
            disturbance.Amount += share;
        }
    }

    /// <summary>
    /// Gets the current decayed disturbance of an entity.
    /// </summary>
    public bool TryGetDisturbance(EntityUid uid, out double amount)
    {
        if (TryComp<GlimmerDisturbanceComponent>(uid, out var disturbance))
        {
            amount = disturbance.Amount;
            return true;
        }

        amount = 0;
        return false;
    }
}
