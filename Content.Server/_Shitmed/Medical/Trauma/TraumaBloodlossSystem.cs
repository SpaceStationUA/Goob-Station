using Content.Server._Pirate.Medical.WoundPressure;
using Content.Server._Shitmed.Medical.Tourniquet;
using Content.Server.Body.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Traumas; // Pirate
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems; // Pirate
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Rejuvenate; // Pirate
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Shitmed.Medical.Trauma;

public sealed partial class TraumaBloodlossSystem : EntitySystem
{
    [Dependency] private BloodstreamSystem _blood = default!;
    [Dependency] private BodySystem _body = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SharedContainerSystem _container = default!;

    [Dependency] private readonly TraumaSystem _trauma = default!; // Pirate

    private const string TourniquetContainerId = "Tourniquet";
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<EntityUid, float> _totals = new();
    private readonly List<EntityUid> _stopped = new();
    private TimeSpan _nextUpdate;

    // Pirate: surgery must see a bleed source immediately, even between the tourniquet checks.
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TraumaBloodlossComponent, TraumaInducedEvent>(OnInduced);
        SubscribeLocalEvent<TraumaBloodlossComponent, TraumaBeingRemovedEvent>(OnRemoved);
        SubscribeLocalEvent<ConstantBleedComponent, RejuvenateEvent>(OnRejuvenate);
    }

    private void OnInduced(Entity<TraumaBloodlossComponent> ent, ref TraumaInducedEvent args)
    {
        if (TryComp<BodyPartComponent>(args.Trauma.Comp.HoldingWoundable, out var part)
            && part.Body is { } body && HasComp<BloodstreamComponent>(body))
            EnsureComp<ConstantBleedComponent>(body);
    }

    private void OnRemoved(Entity<TraumaBloodlossComponent> ent, ref TraumaBeingRemovedEvent args)
    {
        if (!TryComp<BodyPartComponent>(args.Trauma.Comp.HoldingWoundable, out var part)
            || part.Body is not { } body
            || !TryComp<ConstantBleedComponent>(body, out var bleed))
            return;

        if (_trauma.TryGetBodyTraumas(body, out var remaining))
        {
            foreach (var trauma in remaining)
            {
                if (HasComp<TraumaBloodlossComponent>(trauma))
                    return;
            }
        }

        if (TryComp<BloodstreamComponent>(body, out var bloodstream))
            _blood.ReduceConstantBleed((body, bloodstream), bleed.Amount);

        RemComp<ConstantBleedComponent>(body);
    }

    private void OnRejuvenate(Entity<ConstantBleedComponent> ent, ref RejuvenateEvent args)
    {
        RemComp<ConstantBleedComponent>(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_timing.CurTime < _nextUpdate)
            return;

        _nextUpdate = _timing.CurTime + UpdateInterval;

        CollectTotals();

        foreach (var body in _totals.Keys)
        {
            EnsureComp<ConstantBleedComponent>(body);
        }

        _stopped.Clear();
        var query = EntityQueryEnumerator<ConstantBleedComponent, BloodstreamComponent>();
        while (query.MoveNext(out var uid, out var bleed, out var bloodstream))
        {
            var amount = _totals.GetValueOrDefault(uid);
            // Pirate: clotting can reduce the previous trauma floor. Any excess belongs to other sources.
            var previous = MathF.Min(bleed.Amount, bloodstream.BleedAmountNotFromWounds);
            if (amount < previous)
                _blood.ReduceConstantBleed((uid, bloodstream), previous - amount);
            else if (amount > previous)
                _blood.TryModifyBleedAmount((uid, bloodstream), amount - previous);

            bleed.Amount = amount;
            if (amount <= 0f)
                _stopped.Add(uid);
        }

        foreach (var uid in _stopped)
        {
            RemComp<ConstantBleedComponent>(uid);
        }
    }

    private void CollectTotals()
    {
        _totals.Clear();
        var query = EntityQueryEnumerator<TraumaBloodlossComponent, TraumaComponent>();
        while (query.MoveNext(out var uid, out var bloodloss, out var trauma))
        {
            if (HasComp<WoundPressureComponent>(uid) // Pirate: suppress only while the artery is held.
                || EntityManager.IsQueuedForDeletion(uid) // Pirate: surgery already removed this trauma.
                || trauma.HoldingWoundable is not { } woundable
                || !TryComp<BodyPartComponent>(woundable, out var part)
                || part.Body is not { } body
                || TerminatingOrDeleted(body)
                || !HasComp<BloodstreamComponent>(body) // Pirate: no constant bleed on bloodless bodies.
                || IsTourniqueted(body, woundable))
                continue;

            _totals[body] = _totals.GetValueOrDefault(body) + bloodloss.Amount;
        }
    }

    private bool IsTourniqueted(EntityUid body, EntityUid part)
    {
        if (!_container.TryGetContainer(body, TourniquetContainerId, out var container))
            return false;

        foreach (var item in container.ContainedEntities)
        {
            if (!TryComp<TourniquetComponent>(item, out var tourniquet) || tourniquet.BodyPartTorniqueted is not { } tied)
                continue;

            EntityUid? current = part;
            while (current is { } uid)
            {
                if (uid == tied)
                    return true;

                current = _body.GetParentPartOrNull(uid);
            }
        }

        return false;
    }
}
