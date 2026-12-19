// SPDX-License-Identifier: MIT
// Ported from Moffstation c76ab7b2, see LICENSE-Moffstation.txt.

using Content.Shared.Dice;
using Content.Shared.Interaction;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Content.Shared.Xenoarchaeology.Artifact.XAT;

namespace Content.Shared._Pirate.Xenoarchaeology;

public sealed partial class XATDiceRollSystem : BaseXATSystem<XATDiceRollComponent>
{
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DiceComponent, DiceRolledEvent>(OnRoll);
    }

    private void OnRoll(Entity<DiceComponent> ent, ref DiceRolledEvent args)
    {
        var query = EntityQueryEnumerator<XATDiceRollComponent, XenoArtifactNodeComponent>();
        while (query.MoveNext(out var uid, out var comp, out var node))
        {
            if (comp.RequiredSides != ent.Comp.Sides && comp.RequiredSides is not null)
                continue;
            if (comp.TriggerValue > ent.Comp.CurrentValue)
                continue;

            if (node.Attached is not { } attached || !TryComp<XenoArtifactComponent>(attached, out var component))
                continue;

            Entity<XenoArtifactComponent> artifact = (attached, component);

            if (!CanTrigger(artifact, (uid, node)))
                continue;

            // A game through a wall should not disrupt an experiment in the lab.
            if (_interaction.InRangeUnobstructed(ent.Owner, attached, comp.Range))
                Trigger(artifact, (uid, comp, node));
        }
    }
}
