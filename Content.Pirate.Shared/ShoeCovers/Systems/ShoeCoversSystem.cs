using Content.Shared._Pirate.ShoeCovers;
using System.Numerics;

using Content.Pirate.Shared.ShoeCovers.Components;
using Content.Pirate.Shared.ShoeCovers.Events;
using Content.Goobstation.Shared.Clothing.Components;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.DoAfter;
using Content.Shared.Gravity;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Verbs;
using Content.Shared.Whitelist;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.ShoeCovers.Systems;

public sealed partial class ShoeCoversSystem : EntitySystem
{
    private const string ShoesSlot = "shoes";
    private const float TeleportDistance = 2f;
    [Dependency] private SharedAudioSystem _audio = default!;
    [Dependency] private SharedDoAfterSystem _doAfter = default!;
    [Dependency] private SharedGravitySystem _gravity = default!;
    [Dependency] private SharedInteractionSystem _interaction = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private INetManager _net = default!;
    [Dependency] private SharedTransformSystem _transform = default!;
    [Dependency] private EntityWhitelistSystem _whitelist = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<WrappedShoesComponent, GetVerbsEvent<AlternativeVerb>>(OnGetVerbs);
        SubscribeLocalEvent<ShoeCoversWrapComponent, AfterInteractEvent>(OnApply);
        SubscribeLocalEvent<ShoeCoversWrapComponent, WrappedShoesDoAfterEvent>(OnApplyFinished);
        SubscribeLocalEvent<ShoeCoversWearerComponent, MoveEvent>(OnMove);
    }

    private bool CanCover(Entity<ShoeCoversWrapComponent> covers, EntityUid shoes)
    {

        return !EntityManager.IsQueuedForDeletion(covers.Owner)
            && !EntityManager.IsQueuedForDeletion(shoes)
            && !TerminatingOrDeleted(shoes)
            && !HasComp<WrappedShoesComponent>(shoes)
            && TryComp<ClothingComponent>(shoes, out var clothing)

            && (clothing.Slots & SlotFlags.FEET) != 0
            && _whitelist.CheckBoth(shoes, blacklist: covers.Comp.Blacklist);
    }

    private void OnApply(Entity<ShoeCoversWrapComponent> covers, ref AfterInteractEvent args)
    {
        var target = args.Target;
        if (args.Handled || !args.CanReach || target == null || !CanCover(covers, target.Value))
            return;

        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User,
            covers.Comp.WrapDelay, new WrappedShoesDoAfterEvent(), covers, target: target.Value, used: covers)
        {
            NeedHand = true,
            BreakOnMove = true,
            BreakOnDamage = true,
        });
    }

    private void OnApplyFinished(Entity<ShoeCoversWrapComponent> covers, ref WrappedShoesDoAfterEvent args)
    {
        var target = args.Target;

        if (args.Handled || args.Cancelled || target == null || !CanCover(covers, target.Value)
            || !_interaction.IsAccessible(args.User, target.Value) || !_interaction.InRangeUnobstructed(args.User, target.Value)
            || !covers.Comp.AddedComponents.TryGetComponent<WrappedShoesComponent>(Factory, out _))
            return;

        var shoes = target.Value;
        EntityManager.AddComponents(shoes, covers.Comp.AddedComponents, removeExisting: false);
        var coating = Comp<WrappedShoesComponent>(shoes);

        coating.CreatedGrantComponent = !TryComp<ClothingGrantComponentComponent>(shoes, out var grant);
        if (grant == null)
            grant = EnsureComp<ClothingGrantComponentComponent>(shoes);
        var key = Factory.GetComponentName<ShoeCoversWearerComponent>();

        coating.AddedWearerGrant = grant.Components.TryAdd(key,
            new EntityPrototype.ComponentRegistryEntry(Factory.GetComponent<ShoeCoversWearerComponent>()));

        var parent = Transform(shoes).ParentUid;
        if (coating.AddedWearerGrant && TryComp<InventoryComponent>(parent, out var inventory)
            && _inventory.TryGetSlotEntity(parent, ShoesSlot, out var equipped, inventory) && equipped == shoes
            && !HasComp<ShoeCoversWearerComponent>(parent))
        {
            EnsureComp<ShoeCoversWearerComponent>(parent);

            grant.Active[key] = true;
        }

        args.Handled = true;
        _audio.PlayPredicted(covers.Comp.WrapSound, shoes, args.User);

        QueueDel(covers);
    }

    private void OnGetVerbs(Entity<WrappedShoesComponent> ent, ref GetVerbsEvent<AlternativeVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract)
            return;

        var user = args.User;
        args.Verbs.Add(new AlternativeVerb
        {
            Text = Loc.GetString("shoe-covers-verb-remove"),
            Act = () => RemoveCovers(ent, user, Transform(ent).ParentUid, user),
        });
    }

    private void OnMove(Entity<ShoeCoversWearerComponent> wearer, ref MoveEvent args)
    {

        if (_net.IsClient)
            return;
        if (!_inventory.TryGetSlotEntity(wearer.Owner, ShoesSlot, out var shoes)
            || !TryComp<WrappedShoesComponent>(shoes, out var coating)
            || !args.OldPosition.IsValid(EntityManager) || !args.NewPosition.IsValid(EntityManager))
            return;

        var distance = GetDistance(args);

        if (distance == 0
            || _gravity.IsWeightless(wearer.Owner)
            || distance > TeleportDistance)
            return;

        coating.Distance += distance;
        if (coating.Distance >= coating.MaxDistance)
            RemoveCovers((shoes.Value, coating), wearer.Owner, wearer.Owner, null);
    }

    private float GetDistance(in MoveEvent args)
    {

        if (args.OldPosition.EntityId == args.NewPosition.EntityId)
            return Vector2.Distance(args.OldPosition.Position, args.NewPosition.Position);

        var oldMap = _transform.ToMapCoordinates(args.OldPosition);
        var newMap = _transform.ToMapCoordinates(args.NewPosition);
        if (oldMap.MapId == newMap.MapId && newMap.MapId != MapId.Nullspace)
            return Vector2.Distance(oldMap.Position, newMap.Position);

        return 0f;
    }

    private void RemoveCovers(Entity<WrappedShoesComponent> shoes, EntityUid dropAt, EntityUid? wearer, EntityUid? user)
    {

        var trash = shoes.Comp.UnwrapTrash;
        var sound = shoes.Comp.UnwrapSound;

        if (shoes.Comp.AddedWearerGrant && TryComp<ClothingGrantComponentComponent>(shoes, out var grant))
        {
            var key = Factory.GetComponentName<ShoeCoversWearerComponent>();
            grant.Components.Remove(key);
            if (grant.Active.Remove(key, out var active) && active && wearer != null)
                RemCompDeferred<ShoeCoversWearerComponent>(wearer.Value);

            if (shoes.Comp.CreatedGrantComponent && grant.Components.Count == 0)
                RemComp<ClothingGrantComponentComponent>(shoes);
        }

        RemComp<WrappedShoesComponent>(shoes);
        _audio.PlayPredicted(sound, dropAt, user);
        if (trash != null)
            PredictedSpawnAtPosition(trash.Value, Transform(dropAt).Coordinates);
    }
}
