// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Stains.Components;
using Content.Pirate.Shared.Stains.Systems;
using Content.Pirate.Shared.Wetness.Components;
using Content.Pirate.Shared.Wetness.Systems;
using Content.Server._Funkystation.WallStains.Systems;
using Content.Shared._Funkystation.WallStains.Components;
using Content.Shared._Pirate.Snow;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Fluids.Components;

namespace Content.Server._Pirate.Snow;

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
    [Dependency] private SharedStainSystem _stains = default!;
    [Dependency] private SharedWetnessSystem _wetness = default!;
    [Dependency] private WallStainSystem _wallStains = default!;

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

        var isStain = TryComp<StainableComponent>(uid, out var item) && name == item.SolutionName;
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
        if (!_solutions.TryGetSolution(ent.Owner, ent.Comp.SolutionName, out var solEnt, out var solution) ||
            !solution.ContainsPrototype(SnowSolutionChangedEvent.SnowReagent))
        {
            RemComp<MeltingSnowComponent>(ent);
            return;
        }

        if (!TryComp<StainableComponent>(ent, out _))
        {
            var melted = solution.RemoveReagent(SnowSolutionChangedEvent.SnowReagent, MeltPerTick, ignoreReagentData: true);
            solution.AddReagent(WaterReagent, melted);
            _solutions.UpdateChemicals(solEnt.Value);
            if (TryComp<WallStainComponent>(ent, out var wallStain))
                _wallStains.RefreshStainVisuals((ent.Owner, wallStain));
            return;
        }

        var amount = FixedPoint2.Min(MeltPerTick, solution.GetTotalPrototypeQuantity(SnowSolutionChangedEvent.SnowReagent));
        if (amount == solution.Volume)
        {
            _stains.TryCleanStain(ent.Owner);
        }
        else
        {
            amount = solution.RemoveReagent(SnowSolutionChangedEvent.SnowReagent, amount, ignoreReagentData: true);
            _solutions.UpdateChemicals(solEnt.Value);
        }

        if (TryComp<WettableComponent>(ent, out var wettable))
            _wetness.AddWetness((ent.Owner, wettable), amount);
    }
}
