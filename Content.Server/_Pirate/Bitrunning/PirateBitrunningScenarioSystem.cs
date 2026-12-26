// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Hands;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Storage.Components;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioBarrierComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioSwitchComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningScenarioKitComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningStartActiveComponent : Component;

/// <summary>
/// Nova's engagement_control button permanently clears the barriers between the two teams.
/// </summary>
public sealed partial class PirateBitrunningScenarioSystem : EntitySystem
{
    [Dependency] private readonly ItemToggleSystem _toggle = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningStartActiveComponent, GotEquippedHandEvent>(OnFirstEquip);
        SubscribeLocalEvent<PirateBitrunningScenarioSwitchComponent, ActivateInWorldEvent>(OnActivate);
        SubscribeLocalEvent<PirateBitrunningScenarioKitComponent, StorageAfterOpenEvent>(OnKitOpened);
    }

    private void OnFirstEquip(Entity<PirateBitrunningStartActiveComponent> ent, ref GotEquippedHandEvent args)
    {
        // The base shield starts powered down. Deploy the NPC's gear only when it is in hand.
        if (_toggle.TryActivate(ent.Owner, args.User, predicted: false, showPopup: false))
            RemCompDeferred<PirateBitrunningStartActiveComponent>(ent.Owner);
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
