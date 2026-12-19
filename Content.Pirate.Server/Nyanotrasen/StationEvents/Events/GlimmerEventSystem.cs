using Content.Server.Psionics.Glimmer;
using Content.Server.StationEvents.Events;
using Content.Shared._DV.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Psionics.Glimmer;

namespace Content.Server.Nyanotrasen.StationEvents.Events;

public sealed class GlimmerEventSystem : StationEventSystem<GlimmerEventComponent>
{
    [Dependency] private readonly GlimmerSystem _glimmerSystem = default!;
    [Dependency] private readonly GlimmerDisturbanceSystem _disturbance = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RandomSentienceTargetsSelectedEvent>(OnRandomSentienceTargetsSelected);
    }

    private void OnRandomSentienceTargetsSelected(ref RandomSentienceTargetsSelectedEvent ev)
    {
        if (!HasComp<GlimmerEventComponent>(ev.Rule))
            return;

        foreach (var target in ev.Targets)
            _disturbance.RegisterAffected(ev.Rule, target);
    }

    protected override void Ended(EntityUid uid, GlimmerEventComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        base.Ended(uid, component, gameRule, args);
        var requested = RobustRandom.Next(component.GlimmerBurnLower, component.GlimmerBurnUpper + 1);
        var before = _glimmerSystem.Glimmer;
        _glimmerSystem.AdjustGlimmer(-requested, "glimmer station event ended", uid);
        var glimmerBurned = before - _glimmerSystem.Glimmer;
        // The event entity itself is not tracked, so give its disturbance to the entities it affected.
        _disturbance.DistributeToAffected(uid, -glimmerBurned);

        var reportEv = new GlimmerEventEndedEvent(component.SophicReport, glimmerBurned);
        RaiseLocalEvent(ref reportEv);
    }
}
