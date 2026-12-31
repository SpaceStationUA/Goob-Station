using Content.Server.NPC;
using Content.Server.NPC.HTN;
using Content.Server.NPC.HTN.PrimitiveTasks;

namespace Content.Pirate.Server.Brimdemon;

public sealed partial class BrimdemonHuntOperator : HTNOperator
{
    [Dependency] private readonly IEntityManager _entManager = default!;
    private BrimdemonSystem _brimdemon = default!;

    [DataField] public string TargetKey = "Target";

    public override void Initialize(IEntitySystemManager sysManager)
    {
        base.Initialize(sysManager);
        _brimdemon = sysManager.GetEntitySystem<BrimdemonSystem>();
    }

    public override HTNOperatorStatus Update(NPCBlackboard blackboard, float frameTime)
    {
        var owner = blackboard.GetValue<EntityUid>(NPCBlackboard.Owner);

        if (!blackboard.TryGetValue<EntityUid>(TargetKey, out var target, _entManager))
            return HTNOperatorStatus.Failed;

        return _brimdemon.Hunt(owner, target);
    }

    public override void TaskShutdown(NPCBlackboard blackboard, HTNOperatorStatus status)
    {
        base.TaskShutdown(blackboard, status);
        Stop(blackboard);
    }

    public override void PlanShutdown(NPCBlackboard blackboard)
    {
        base.PlanShutdown(blackboard);
        Stop(blackboard);
    }

    private void Stop(NPCBlackboard blackboard)
    {
        _brimdemon.StopHunt(blackboard.GetValue<EntityUid>(NPCBlackboard.Owner));
        blackboard.Remove<EntityUid>(TargetKey);
    }
}
