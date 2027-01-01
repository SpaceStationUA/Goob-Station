// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Popups;
using Content.Shared._EinsteinEngines.Language.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Actions.Events;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;

namespace Content.Server._Pirate.Bitrunning;

public enum PirateBitrunningUtility
{
    Grip,
    Access,
    Languages,
    Pizza,
}

[RegisterComponent]
public sealed partial class PirateBitrunningUtilityComponent : Component
{
    [DataField(required: true)]
    public PirateBitrunningUtility Effect;

    public EntityUid? Dispensed;
}

[RegisterComponent]
public sealed partial class PirateBitrunningGripComponent : Component;

public sealed class PirateBitrunningUtilitySystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningUtilityComponent, UseInHandEvent>(OnUse);
        SubscribeLocalEvent<PirateBitrunningGripComponent, DisarmAttemptEvent>(OnDisarm);
    }

    private void OnDisarm(Entity<PirateBitrunningGripComponent> ent, ref DisarmAttemptEvent args)
    {
        if (HasComp<PirateBitrunningAvatarComponent>(ent) && args.TargetItemInHandUid != null)
            args.Cancelled = true;
    }

    private void OnUse(Entity<PirateBitrunningUtilityComponent> ent, ref UseInHandEvent args)
    {
        if (args.Handled || !HasComp<PirateBitrunningAvatarComponent>(args.User) ||
            EntityManager.IsQueuedForDeletion(ent.Owner))
            return;

        args.Handled = true;
        var user = args.User;
        switch (ent.Comp.Effect)
        {
            case PirateBitrunningUtility.Grip:
                EnsureComp<PirateBitrunningGripComponent>(user);
                break;
            case PirateBitrunningUtility.Languages:
                EnsureComp<UniversalLanguageSpeakerComponent>(user);
                break;
            case PirateBitrunningUtility.Access:
            case PirateBitrunningUtility.Pizza:
                // One live item per dispenser prevents filling the map by repeatedly clicking the package.
                if (ent.Comp.Dispensed is { } previous && !TerminatingOrDeleted(previous))
                {
                    _popup.PopupEntity(Loc.GetString("pirate-bitrunner-utility-busy"), user, user);
                    return;
                }

                var id = ent.Comp.Effect == PirateBitrunningUtility.Pizza ? "FoodPizzaMeatSlice" : "AccessBreaker";
                var item = SpawnAttachedTo(id, Transform(user).Coordinates);
                ent.Comp.Dispensed = item;
                _hands.TryPickupAnyHand(user, item);
                return;
        }

        _popup.PopupEntity(Loc.GetString("pirate-bitrunner-utility-installed"), user, user);
        QueueDel(ent);
    }
}
