// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Stains;
using Content.Goobstation.Shared.Stains;
using Content.Pirate.Shared.Wetness.Components;
using Content.Pirate.Shared.Wetness.Systems;
using Content.Shared._Funkystation.WallStains;
using Content.Shared._Funkystation.WallStains.Components;
using Content.Shared._Pirate.Snow;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;

namespace Content.Pirate.Server.Snow;

[RegisterComponent]
public sealed partial class MeltingSnowComponent : Component
{
    [DataField]
    public string SolutionName = string.Empty;
}

public sealed partial class SnowMeltSystem : EntitySystem
{
    private const string WaterReagent = "Water";
    private const float MeltInterval = 1f;
    private static readonly FixedPoint2 MeltPerTick = FixedPoint2.New(0.25);

    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private StainSystem _stains = default!;
    [Dependency] private SharedWetnessSystem _wetness = default!;

    private readonly List<Entity<MeltingSnowComponent>> _due = new();
    private float _accumulator;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SnowSolutionChangedEvent>(OnSnowSolutionChanged);
    }

    private void OnSnowSolutionChanged(ref SnowSolutionChangedEvent args)
    {
        var (uid, name) = args;
        if (HasComp<MeltingSnowComponent>(uid) || TerminatingOrDeleted(uid))
            return;

        var isStain = name == string.Empty && HasComp<StainableComponent>(uid);
        var isOnWall = !isStain && TryComp<WallStainComponent>(uid, out var wall) && name == wall.SolutionName;
        var isPuddle = !isStain && !isOnWall && TryComp<PuddleComponent>(uid, out var puddle) && name == puddle.SolutionName;
        if (!isStain && !isOnWall && !isPuddle)
            return;

        AddComp<MeltingSnowComponent>(uid).SolutionName = name;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        _accumulator += frameTime;
        if (_accumulator < MeltInterval)
            return;

        _accumulator -= MeltInterval;

        // Defer changes until after the query because melting can remove this component.
        _due.Clear();
        var query = EntityQueryEnumerator<MeltingSnowComponent>();
        while (query.MoveNext(out var uid, out var melt))
        {
            _due.Add((uid, melt));
        }

        foreach (var ent in _due)
        {
            if (!ent.Comp.Deleted && !TerminatingOrDeleted(ent))
                MeltSnow(ent);
        }
    }

    private void MeltSnow(Entity<MeltingSnowComponent> ent)
    {
        // Upstream stores item stains directly on the component, outside solution containers.
        if (ent.Comp.SolutionName == string.Empty)
        {
            if (!TryComp<StainableComponent>(ent, out var stain) ||
                !stain.Reagents.ContainsPrototype(SnowSolutionChangedEvent.SnowReagent))
            {
                RemComp<MeltingSnowComponent>(ent);
                return;
            }

            var amount = stain.Reagents.RemoveReagent(SnowSolutionChangedEvent.SnowReagent, MeltPerTick, ignoreReagentData: true);
            _stains.UpdateAppearance((ent.Owner, stain));
            if (TryComp<WettableComponent>(ent, out var wettable))
                _wetness.AddWetness((ent.Owner, wettable), amount);
            return;
        }

        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out var solEnt, out var solution) ||
            !solution.ContainsPrototype(SnowSolutionChangedEvent.SnowReagent))
        {
            RemComp<MeltingSnowComponent>(ent);
            return;
        }

        var melted = solution.RemoveReagent(SnowSolutionChangedEvent.SnowReagent, MeltPerTick, ignoreReagentData: true);
        solution.AddReagent(WaterReagent, melted);
        _solutions.UpdateChemicals(solEnt.Value);
        if (HasComp<WallStainComponent>(ent))
        {
            var washed = new WallStainWashedEvent(solution);
            RaiseLocalEvent(ent.Owner, ref washed);
        }
    }
}
