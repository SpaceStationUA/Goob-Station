// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Numerics;
using Content.Shared._Goobstation.Wizard.ArcaneBarrage;
using Content.Shared.Mind.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Input;
using Content.Shared.Interaction;
using Content.Shared.Inventory.VirtualItem;
using Content.Shared.Physics;
using Content.Shared.Placeable;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Input.Binding;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Physics;
using Robust.Shared.Physics.Systems;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.UnderFurniture;

/// <summary>
/// Lets a player put the held item under furniture that someone lying down could crawl under.
/// </summary>
public sealed class SharedUnderFurnitureSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly FixtureSystem _fixtures = default!;
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        CommandBinds.Builder
            .Bind(ContentKeyFunctions.PlaceUnderFurniture, new PointerInputCmdHandler(OnPlacePressed))
            .Register<SharedUnderFurnitureSystem>();

        SubscribeAllEvent<SetLookingUnderFurnitureEvent>(OnSetLooking);
        SubscribeLocalEvent<LookingUnderFurnitureComponent, MindRemovedMessage>(OnMindRemoved);
        SubscribeLocalEvent<LookingUnderFurnitureComponent, PlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<HeldItemPutDownEvent>(OnPutDown);
        SubscribeLocalEvent<UnderFurnitureComponent, MoveEvent>(OnItemMoved);
        SubscribeLocalEvent<UnderFurnitureComponent, EntGotInsertedIntoContainerMessage>(OnItemInserted);
        SubscribeLocalEvent<UnderFurnitureComponent, ComponentRemove>(OnItemRemoved);
        SubscribeLocalEvent<CoveringFurnitureComponent, AnchorStateChangedEvent>(OnFurnitureAnchorChanged);
        SubscribeLocalEvent<CoveringFurnitureComponent, EntityTerminatingEvent>(OnFurnitureTerminating);
    }

    public override void Shutdown()
    {
        base.Shutdown();
        CommandBinds.Unregister<SharedUnderFurnitureSystem>();
    }

    /// <summary>
    /// Anchored furniture that stops someone standing, but not someone crawling.
    /// </summary>
    public bool IsFurniture(EntityUid uid)
    {
        if (!HasComp<PlaceableSurfaceComponent>(uid) ||
            !Transform(uid).Anchored ||
            !TryComp<FixturesComponent>(uid, out var fixtures))
            return false;

        const int blocksCrawling = (int) (CollisionGroup.Impassable | CollisionGroup.HighImpassable | CollisionGroup.LowImpassable);
        var coversItems = false;

        foreach (var fixture in fixtures.Fixtures.Values)
        {
            if (!fixture.Hard)
                continue;

            if ((fixture.CollisionLayer & blocksCrawling) != 0)
                return false;

            coversItems |= (fixture.CollisionLayer & (int) CollisionGroup.MidImpassable) != 0;
        }

        return coversItems;
    }

    public bool TryPlaceUnder(EntityUid user, EntityCoordinates coords)
    {
        if (!TryComp<HandsComponent>(user, out var hands) ||
            !_hands.TryGetActiveItem((user, hands), out var item) ||
            HasComp<VirtualItemComponent>(item) ||
            // Placement must not discard an item that only Q can dismiss.
            HasComp<DeleteOnDropAttemptComponent>(item) ||
            !TryGetFurniture(coords, out var target))
            return false;

        // Without access (from inside a locker, say) the drop would leave the item where the user is.
        if (!_interaction.IsAccessible(user, target.Value) ||
            !_interaction.InRangeUnobstructed(user, coords, popup: true) ||
            !_hands.TryDrop((user, hands), item.Value, coords))
            return false;

        // The drop can land short of the click, so look at where the item really is.
        return TryCover(user, item.Value);
    }

    private bool TryCover(EntityUid user, EntityUid item)
    {
        // A normal drop inside a container keeps the item inside it, even above a table.
        if (TerminatingOrDeleted(item) || _containers.IsEntityInContainer(item) ||
            !TryGetFurniture(Transform(item).Coordinates, out var furniture))
            return false;

        var under = EnsureComp<UnderFurnitureComponent>(item);
        under.Furniture = furniture;
        Dirty(item, under);
        EnsureComp<CoveringFurnitureComponent>(furniture.Value).Items.Add(item);

        _popup.PopupClient(Loc.GetString("under-furniture-placed"), furniture.Value, user);
        return true;
    }

    private void OnSetLooking(SetLookingUnderFurnitureEvent ev, EntitySessionEventArgs args)
    {
        if (args.SenderSession.AttachedEntity is not { } user)
            return;

        if (ev.Enabled)
            EnsureComp<LookingUnderFurnitureComponent>(user);
        else
            RemComp<LookingUnderFurnitureComponent>(user);
    }

    // The mode is the player's choice, so it must not pass to whoever gets the body next.
    private void OnMindRemoved(Entity<LookingUnderFurnitureComponent> ent, ref MindRemovedMessage args)
    {
        RemCompDeferred<LookingUnderFurnitureComponent>(ent);
    }

    // Visiting a ghost detaches the player without removing the body's mind.
    private void OnPlayerDetached(Entity<LookingUnderFurnitureComponent> ent, ref PlayerDetachedEvent args)
    {
        RemCompDeferred<LookingUnderFurnitureComponent>(ent);
    }

    private void OnPutDown(ref HeldItemPutDownEvent args)
    {
        if (HasComp<LookingUnderFurnitureComponent>(args.User))
            TryCover(args.User, args.Item);
    }

    private bool OnPlacePressed(ICommonSession? session, EntityCoordinates coords, EntityUid uid)
    {
        if (session?.AttachedEntity is { } user && coords.IsValid(EntityManager))
            TryPlaceUnder(user, coords);

        return false;
    }

    private bool TryGetFurniture(EntityCoordinates coords, [NotNullWhen(true)] out EntityUid? furniture)
    {
        furniture = null;

        if (!coords.IsValid(EntityManager))
            return false;

        // The coordinates can be relative to the map rather than to the grid.
        var mapCoords = _transform.ToMapCoordinates(coords);
        if (!_map.TryFindGridAt(mapCoords, out var grid, out var gridComp))
            return false;

        var anchored = _map.GetAnchoredEntitiesEnumerator(grid, gridComp, _map.TileIndicesFor(grid, gridComp, coords));
        while (anchored.MoveNext(out var uid))
        {
            // The rest of the tile is open floor, such as around a round table.
            if (!IsFurniture(uid.Value) || !IsBeneath(uid.Value, mapCoords.Position))
                continue;

            furniture = uid;
            return true;
        }

        return false;
    }

    private bool IsBeneath(EntityUid furniture, Vector2 worldPosition)
    {
        var transform = _physics.GetPhysicsTransform(furniture);

        foreach (var fixture in Comp<FixturesComponent>(furniture).Fixtures.Values)
        {
            if (fixture.Hard && _fixtures.TestPoint(fixture.Shape, transform, worldPosition))
                return true;
        }

        return false;
    }

    private void OnItemMoved(Entity<UnderFurnitureComponent> ent, ref MoveEvent args)
    {
        // Moves made while the client applies server state (such as leaving PVS) are the server's business.
        if (_timing.ApplyingState)
            return;

        if (!TryGetFurniture(args.NewPosition, out var furniture) || furniture != ent.Comp.Furniture)
            RemCompDeferred<UnderFurnitureComponent>(ent);
    }

    private void OnItemInserted(Entity<UnderFurnitureComponent> ent, ref EntGotInsertedIntoContainerMessage args)
    {
        RemCompDeferred<UnderFurnitureComponent>(ent);
    }

    private void OnFurnitureAnchorChanged(Entity<CoveringFurnitureComponent> ent, ref AnchorStateChangedEvent args)
    {
        if (!args.Anchored && !args.Detaching && !_timing.ApplyingState)
            ReleaseAll(ent);
    }

    private void OnFurnitureTerminating(Entity<CoveringFurnitureComponent> ent, ref EntityTerminatingEvent args)
    {
        ReleaseAll(ent);
    }

    private void ReleaseAll(Entity<CoveringFurnitureComponent> ent)
    {
        foreach (var item in new List<EntityUid>(ent.Comp.Items))
        {
            if (TryComp<UnderFurnitureComponent>(item, out var under) && under.Furniture == ent.Owner)
                RemCompDeferred<UnderFurnitureComponent>(item);
        }

        ent.Comp.Items.Clear();
    }

    // Also runs when the item itself is deleted or the client rolls back a predicted placement.
    private void OnItemRemoved(Entity<UnderFurnitureComponent> ent, ref ComponentRemove args)
    {
        if (TryComp<CoveringFurnitureComponent>(ent.Comp.Furniture, out var covering))
            covering.Items.Remove(ent.Owner);
    }
}
