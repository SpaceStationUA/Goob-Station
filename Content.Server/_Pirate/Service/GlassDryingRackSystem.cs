// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Storage;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Service;

[RegisterComponent]
public sealed partial class GlassDryingRackComponent : Component
{
    public bool Draining;
}

/// <summary>
/// Based on Starlight #6568 (SevenShades, MIT). Keep overflow in the glasses until the
/// tray can accept it. Inserting an item into storage must not cause unowned chemical spills.
/// </summary>
public sealed class GlassDryingRackSystem : EntitySystem
{
    private const string Tray = "tray";
    private static readonly FixedPoint2 DrainAmount = FixedPoint2.New(2);
    private TimeSpan _nextDrain;

    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<GlassDryingRackComponent, EntInsertedIntoContainerMessage>(OnGlassInserted);
        SubscribeLocalEvent<GlassDryingRackComponent, GetVerbsEvent<AlternativeVerb>>(OnPickLast);
    }

    private void OnPickLast(Entity<GlassDryingRackComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null ||
            !TryComp<StorageComponent>(ent, out var storage) || storage.Container.Count == 0)
            return;

        var user = args.User;
        var last = storage.Container.ContainedEntities[^1];
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("pirate-drying-rack-take"),
            Act = () =>
            {
                if (storage.Container.Contains(last))
                    _hands.TryPickupAnyHand(user, last);
            },
        });
    }

    private void OnGlassInserted(Entity<GlassDryingRackComponent> ent, ref EntInsertedIntoContainerMessage args)
    {
        if (args.Container.ID != StorageComponent.ContainerId ||
            !_solutions.TryGetSolution(ent.Owner, Tray, out var tray, out var liquid))
            return;

        FillTray(tray.Value, args.Entity);
        ent.Comp.Draining = liquid.Volume > 0;
    }

    private void FillTray(Entity<SolutionComponent> tray, EntityUid glass)
    {
        if (_solutions.TryGetDrainableSolution(glass, out var source, out var drink) &&
            _solutions.TryTransferSolution(tray, drink, drink.Volume))
            _solutions.UpdateChemicals(source.Value);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextDrain)
            return;

        _nextDrain = _timing.CurTime + TimeSpan.FromSeconds(1);
        var query = EntityQueryEnumerator<GlassDryingRackComponent, StorageComponent>();
        while (query.MoveNext(out var uid, out var rack, out var storage))
        {
            if (!rack.Draining || !_solutions.TryGetSolution(uid, Tray, out var tray, out var liquid))
                continue;

            var full = liquid.AvailableVolume == 0;
            _solutions.SplitSolution(tray.Value, FixedPoint2.Min(DrainAmount, liquid.Volume));
            if (full)
            {
                foreach (var glass in storage.Container.ContainedEntities)
                {
                    FillTray(tray.Value, glass);
                    if (liquid.AvailableVolume == 0)
                        break;
                }
            }

            rack.Draining = liquid.Volume > 0;
        }
    }
}
