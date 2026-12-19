// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Shared.Mobs.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.StationEvents;

[RegisterComponent, NetworkedComponent]
public sealed partial class LivingLuggageComponent : Component;

public sealed class LuggageSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<LivingLuggageComponent, EntityStorageInsertedIntoAttemptEvent>(OnInsert);
    }

    private void OnInsert(Entity<LivingLuggageComponent> ent, ref EntityStorageInsertedIntoAttemptEvent args)
    {
        // Some pets also have Item and cannot open the lid from inside.
        if (HasComp<MobStateComponent>(args.ItemToInsert))
            args.Cancelled = true;
    }
}
