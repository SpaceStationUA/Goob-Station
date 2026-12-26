// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Throwing;
using Content.Shared.Throwing;

namespace Content.Server._Pirate.Throwing;

/// <summary>Limit termination handling to entities that have actually thrown something.</summary>
[RegisterComponent, UnsavedComponent]
public sealed partial class ThrowerCleanupComponent : Component;

public sealed class ThrowerCleanupSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ThrownItemComponent, ComponentInit>(OnThrownInit);
        SubscribeLocalEvent<ThrowerCleanupComponent, EntityTerminatingEvent>(OnThrowerTerminating);
    }

    private void OnThrownInit(Entity<ThrownItemComponent> ent, ref ComponentInit args)
    {
        if (ent.Comp.Thrower is not { } thrower)
            return;

        if (TerminatingOrDeleted(thrower))
            ent.Comp.Thrower = null;
        else
            EnsureComp<ThrowerCleanupComponent>(thrower);
    }

    private void OnThrowerTerminating(Entity<ThrowerCleanupComponent> ent, ref EntityTerminatingEvent args)
    {
        // Both components can be sent to new observers while the item is still in flight.
        // Prediction has its own lifetime, so clear its reference independently.
        var items = AllEntityQuery<ThrownItemComponent>();
        while (items.MoveNext(out var uid, out var thrown))
        {
            if (thrown.Thrower != ent.Owner)
                continue;

            thrown.Thrower = null;
            Dirty(uid, thrown);
        }

        var predictions = AllEntityQuery<PredictedThrownItemComponent>();
        while (predictions.MoveNext(out var uid, out var predicted))
        {
            if (predicted.Thrower != ent.Owner)
                continue;

            predicted.Thrower = null;
            Dirty(uid, predicted);
        }
    }
}
