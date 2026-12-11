// SPDX-FileCopyrightText: 2025 MarkerWicker <markerWicker@proton.me>
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Client.Eye;
using Content.Pirate.Shared.Traits;
using Content.Shared._Pirate.Clothing.ModularHud.Components;
using Content.Shared._Pirate.Clothing.ModularHud.Systems;
using Content.Shared.Flash.Components;
using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Player;

namespace Content.Pirate.Client.Traits;

/// <summary>
/// Handles the photophobia overlay for the local player.
/// </summary>
public sealed class PhotophobiaSystem : SharedPhotophobiaSystem
{
    [Dependency] private readonly IPlayerManager _player = default!;
    [Dependency] private readonly IOverlayManager _overlayManager = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedModularHudSystem _hud = default!;

    private PhotophobiaOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PhotophobiaComponent, ComponentInit>(OnPhotophobiaInit);
        SubscribeLocalEvent<PhotophobiaComponent, ComponentShutdown>(OnPhotophobiaShutdown);
        SubscribeLocalEvent<PhotophobiaComponent, LocalPlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<PhotophobiaComponent, LocalPlayerDetachedEvent>(OnPlayerDetached);
        SubscribeLocalEvent<FlashImmunityComponent, GotEquippedEvent>(OnFlashProtectionEquipped);
        SubscribeLocalEvent<FlashImmunityComponent, GotUnequippedEvent>(OnFlashProtectionUnequipped);
        SubscribeLocalEvent<FlashImmunityComponent, EquipmentHudNeedsRefreshEvent>(OnModuleChanged);

        _overlay = new PhotophobiaOverlay();
    }

    private void SetOverlayActive(bool active)
    {
        if (active)
        {
            if (!_overlayManager.HasOverlay<PhotophobiaOverlay>())
                _overlayManager.AddOverlay(_overlay);

            return;
        }

        _overlayManager.RemoveOverlay(_overlay);
    }

    private void OnPlayerAttached(Entity<PhotophobiaComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        RefreshProtection(ent.Owner);
    }

    private void OnPlayerDetached(Entity<PhotophobiaComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        SetOverlayActive(false);
    }

    private void OnPhotophobiaInit(Entity<PhotophobiaComponent> ent, ref ComponentInit args)
    {
        if (_player.LocalEntity == ent.Owner)
            RefreshProtection(ent.Owner);
    }

    private void OnPhotophobiaShutdown(Entity<PhotophobiaComponent> ent, ref ComponentShutdown args)
    {
        if (_player.LocalEntity == ent.Owner)
            SetOverlayActive(false);
    }

    private void OnFlashProtectionEquipped(Entity<FlashImmunityComponent> ent, ref GotEquippedEvent args)
    {
        if (_player.LocalEntity == args.Equipee && args.SlotFlags != SlotFlags.POCKET)
            SetOverlayActive(false);
    }

    private void OnFlashProtectionUnequipped(Entity<FlashImmunityComponent> ent, ref GotUnequippedEvent args)
    {
        if (_player.LocalEntity == args.Equipee && args.SlotFlags != SlotFlags.POCKET)
            RefreshProtection(args.Equipee);
    }

    private void OnModuleChanged(Entity<FlashImmunityComponent> ent, ref EquipmentHudNeedsRefreshEvent args)
    {
        if (_player.LocalEntity is { } wearer && HasComp<PhotophobiaComponent>(wearer))
            RefreshProtection(wearer);
    }

    private void RefreshProtection(EntityUid wearer)
    {
        SetOverlayActive(HasComp<PhotophobiaComponent>(wearer) && !HasFlashProtection(wearer));
    }

    private bool HasFlashProtection(EntityUid wearer)
    {
        var slots = _inventory.GetSlotEnumerator(wearer, SlotFlags.WITHOUT_POCKET);
        while (slots.NextItem(out var item, out var slot))
        {
            if (TryComp<FlashImmunityComponent>(item, out var protection) && protection.Enabled)
                return true;

            if (!TryComp<ModularHudComponent>(item, out var hud) || (hud.ActiveSlots & slot.SlotFlags) == 0)
                continue;

            foreach (var module in _hud.GetModules((item, hud)))
            {
                if (TryComp<FlashImmunityComponent>(module.Owner, out var lens) && lens.Enabled)
                    return true;
            }
        }

        return false;
    }
}
