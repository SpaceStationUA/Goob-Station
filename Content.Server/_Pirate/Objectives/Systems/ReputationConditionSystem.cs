using Content.Server._Pirate.Objectives.Components;
using Content.Shared._Pirate.Reputation;
using Content.Shared.Objectives.Components;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Objectives.Systems;

/// <summary>
/// Prevents <see cref="ReputationConditionComponent"/> being added if you lack the required reputation.
/// </summary>
public sealed class ReputationConditionSystem : EntitySystem
{
    [Dependency] private readonly ReputationSystem _reputation = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ReputationConditionComponent, ObjectiveAssignedEvent>(OnAssigned);
    }

    internal bool MeetsRequirement(EntityUid mindId, EntityPrototype prototype)
    {
        return !prototype.TryComp<ReputationConditionComponent>(out var condition, EntityManager.ComponentFactory)
            || MeetsRequirement(mindId, condition);
    }

    private bool MeetsRequirement(EntityUid mindId, ReputationConditionComponent condition)
    {
        return (_reputation.GetMindReputation(mindId) ?? 0) >= condition.Reputation;
    }

    private void OnAssigned(Entity<ReputationConditionComponent> ent, ref ObjectiveAssignedEvent args)
    {
        if (!MeetsRequirement(args.MindId, ent.Comp))
            args.Cancelled = true;
    }
}
