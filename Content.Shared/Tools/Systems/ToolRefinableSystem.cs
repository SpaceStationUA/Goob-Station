// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Construction;
using Content.Shared.Interaction;
using Content.Shared.Stacks; // Pirate: improvised shrapnel
using Content.Shared.Storage;
using Content.Shared.Tools.Components;
using Robust.Shared.Network;
using Robust.Shared.Random;

namespace Content.Shared.Tools.Systems;

public sealed class ToolRefinablSystem : EntitySystem
{
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedToolSystem _toolSystem = default!;
    [Dependency] private readonly SharedStackSystem _stack = default!; // Pirate: improvised shrapnel

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ToolRefinableComponent, InteractUsingEvent>(OnInteractUsing);
        SubscribeLocalEvent<ToolRefinableComponent, WelderRefineDoAfterEvent>(OnDoAfter);
    }

    private void OnInteractUsing(EntityUid uid, ToolRefinableComponent component, InteractUsingEvent args)
    {
        // Pirate: avoid allocating a do-after event and quality array for unrelated uses on steel stacks.
        if (args.Handled || !_toolSystem.HasQuality(args.Used, component.QualityNeeded))
            return;

        args.Handled = _toolSystem.UseTool(
            args.Used,
            args.User,
            uid,
            component.RefineTime,
            component.QualityNeeded,
            new WelderRefineDoAfterEvent(),
            fuel: component.RefineFuel);
    }

    private void OnDoAfter(EntityUid uid, ToolRefinableComponent component, WelderRefineDoAfterEvent args)
    {
        if (args.Cancelled)
            return;

        if (_net.IsClient)
            return;

        // Pirate: improvised shrapnel - refining a stack uses up only one item of it.
        // Taken before spawning, so a second do-after on the last item gets nothing.
        var isStack = TryComp<StackComponent>(uid, out var stack);
        if (isStack && !_stack.TryUse((uid, stack), 1))
            return;

        var xform = Transform(uid);
        var spawns = EntitySpawnCollection.GetSpawns(component.RefineResult, _random);
        foreach (var spawn in spawns)
        {
            // Pirate: improvised shrapnel - keep the results of a stack together
            var result = SpawnNextToOrDrop(spawn, uid, xform);
            if (isStack)
                _stack.TryMergeToHands(result, args.User);
        }

        if (!isStack) // Pirate: improvised shrapnel
            Del(uid);
    }
}