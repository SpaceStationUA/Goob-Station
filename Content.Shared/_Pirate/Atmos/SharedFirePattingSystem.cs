// SPDX-License-Identifier: MIT
// Adapted from Starlight #7663.

using Content.Shared.Atmos.Components;
using Content.Shared.Interaction;

namespace Content.Shared._Pirate.Atmos;

/// <summary>Predict the interaction before the default hug. Damage and fire stacks stay server-side.</summary>
public sealed class SharedFirePattingSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CanBeFirePattedComponent, InteractHandEvent>(OnInteract,
            before: new[] { typeof(InteractionPopupSystem) });
    }

    private void OnInteract(EntityUid uid, CanBeFirePattedComponent component, InteractHandEvent args)
    {
        if (args.Handled || args.User == uid || !component.CanBeFirePatted ||
            !HasComp<OnFireComponent>(uid) ||
            !TryComp<FirePatterComponent>(args.User, out var patter) || !patter.CanFirePat)
            return;

        args.Handled = true;
        var ev = new FirePatEvent(args.User, patter);
        RaiseLocalEvent(uid, ref ev);
    }
}

[ByRefEvent]
public readonly record struct FirePatEvent(EntityUid User, FirePatterComponent Patter);
