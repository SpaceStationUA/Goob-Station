// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Interaction;
using Content.Shared.Storage.Components;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioBarrierComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioSwitchComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioKitComponent : Component;

/// <summary>
/// Nova's engagement_control button permanently clears the barriers between the two teams.
/// </summary>
public sealed partial class PirateBitrunningScenarioSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningScenarioSwitchComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<PirateBitrunningScenarioKitComponent, StorageAfterOpenEvent>(OnKitOpened);
    }

    private void OnKitOpened(Entity<PirateBitrunningScenarioKitComponent> ent, ref StorageAfterOpenEvent args)
    {
        QueueDel(ent);
    }

    private void OnActivate(Entity<PirateBitrunningScenarioSwitchComponent> ent, ref ActivateInWorldEvent args)
    {
        if (args.Handled || !args.Complex || Transform(ent).GridUid is not { } grid ||
            TryComp<PirateBitrunningThreatActorComponent>(args.User, out var actor) && actor.BlocksObjectives)
            return;

        args.Handled = true;
        RemoveFromGrid<PirateBitrunningScenarioBarrierComponent>(grid);
        RemoveFromGrid<PirateBitrunningScenarioSwitchComponent>(grid);
    }

    private void RemoveFromGrid<T>(EntityUid grid) where T : Component
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.GridUid == grid)
                QueueDel(uid);
        }
    }
}
