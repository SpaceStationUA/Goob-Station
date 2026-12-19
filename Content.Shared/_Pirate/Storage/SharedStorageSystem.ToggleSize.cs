// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Rinary1, #7425)
// SPDX-License-Identifier: MIT

using Content.Shared.Item;
using Content.Shared.Item.ItemToggle.Components;

namespace Content.Shared.Storage.EntitySystems;

// Adapted from Starlight #7425 (Rinary, MIT). Pirate keeps its existing grid occupancy model.
public abstract partial class SharedStorageSystem
{
    private readonly Dictionary<Vector2i, ulong> _resizeIgnored = [];
    private readonly List<Box2i> _resizeShape = [];

    private void InitializeToggleSizeChecks()
    {
        SubscribeLocalEvent<ItemToggleSizeComponent, ItemToggleActivateAttemptEvent>(OnToggleSizeActivateAttempt);
    }

    private void OnToggleSizeActivateAttempt(Entity<ItemToggleSizeComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (args.Cancelled || !_itemQuery.TryGetComponent(ent.Owner, out var item)
            || !TryGetStorageLocation((ent.Owner, item), out var container, out var storage, out var location))
            return;

        var size = ItemSystem.GetSizePrototype(ent.Comp.ActivatedSize ?? item.Size);
        var tooLarge = size > GetMaxItemSize((container.Owner, storage));
        if (!tooLarge)
        {
            var shape = ent.Comp.ActivatedShape ?? item.Shape ?? size.DefaultShape;
            _resizeIgnored.Clear();
            AddOccupied((ent.Owner, item), location, _resizeIgnored);
            if (TryFitResizedItem(storage, shape, ref location))
                return;
        }

        args.Cancelled = true;
        args.Popup = Loc.GetString(tooLarge ? "comp-storage-too-big" : "comp-storage-insufficient-capacity");
    }

    private void RelocateToggledItem(Entity<ItemComponent?> item, Entity<StorageComponent> storage, ItemStorageLocation location)
    {
        // SizeChanged arrives after mutation. Rebuild without this item to avoid masking a neighbour.
        storage.Comp.StoredItems.Remove(item.Owner);
        UpdateOccupied(storage);
        _resizeIgnored.Clear();
        if (!TryFitResizedItem(storage.Comp, ItemSystem.GetItemShape(item), ref location))
        {
            // A forced size change can bypass the normal activation attempt.
            ContainerSystem.Remove(item.Owner, storage.Comp.Container, force: true);
            return;
        }

        storage.Comp.StoredItems[item.Owner] = location;
        AddOccupiedEntity(storage, item, location);
        UpdateUI((storage.Owner, storage.Comp));
    }

    private bool TryFitResizedItem(StorageComponent storage, IReadOnlyList<Box2i> shape, ref ItemStorageLocation location)
    {
        if (shape.Count == 0)
            return false;

        _resizeShape.Clear();
        SharedItemSystem.GetAdjustedItemShape(_resizeShape, shape, location.Rotation, location.Position);
        var bounds = _resizeShape.GetBoundingBox();
        var grid = storage.Grid.GetBoundingBox();
        if (bounds.Width > grid.Width || bounds.Height > grid.Height)
            return false;

        // Clamp only the overflowing edge. Keep rotation and never rearrange neighbouring items.
        var offset = new Vector2i(
            Math.Clamp(0, grid.Left - bounds.Left, grid.Right - bounds.Right),
            Math.Clamp(0, grid.Bottom - bounds.Bottom, grid.Top - bounds.Top));
        if (offset != Vector2i.Zero)
        {
            location.Position += offset;
            for (var i = 0; i < _resizeShape.Count; i++)
                _resizeShape[i] = _resizeShape[i].Translated(offset);
        }

        return ItemFitsInGridLocation(storage.OccupiedGrid, _resizeShape, _resizeIgnored);
    }
}
