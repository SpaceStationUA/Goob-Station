// SPDX-License-Identifier: AGPL-3.0-or-later
// Based on moff-station/moff-station-14 #1655.
using System.Linq;
using Content.Server.Silicons.Laws;
using Content.Server.StationEvents.Events;
using Content.Shared.GameTicking.Components;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(LawBreakerVirusRule))]
public sealed partial class LawBreakerVirusRuleComponent : Component
{
    [DataField(required: true)]
    public List<LocId> Directives = new();
}

public sealed class LawBreakerVirusRule : StationEventSystem<LawBreakerVirusRuleComponent>
{
    [Dependency] private readonly SiliconLawSystem _laws = default!;

    protected override void Started(EntityUid uid, LawBreakerVirusRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (component.Directives.Count == 0 || !TryGetRandomStation(out var station))
            return;

        // Pirate: share only the last, low-priority directive. Never replace a silicon's original laws.
        var directive = RobustRandom.Pick(component.Directives);
        var query = EntityQueryEnumerator<SiliconLawBoundComponent, IonStormTargetComponent, TransformComponent>();
        while (query.MoveNext(out var target, out var bound, out var ion, out var xform))
        {
            if (ion.Chance <= 0 || CompOrNull<StationMemberComponent>(xform.GridUid)?.Station != station)
                continue;

            var current = _laws.GetLaws(target, bound);
            if (current.Laws.Count == 0 || current.Laws.Exists(law => law.LawString == directive.ToString()))
                continue;

            var updated = current.Clone();
            updated.Laws.Add(new SiliconLaw
            {
                LawString = directive.ToString(),
                Order = current.Laws.Max(law => law.Order) + 1,
            });
            var ev = new IonStormLawsEvent(updated);
            RaiseLocalEvent(target, ref ev);
        }
    }
}
