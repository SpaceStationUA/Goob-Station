// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Goobstation.Wizard.Components;
using Content.Shared._Pirate.Access.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Hands.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Overlays;
using Content.Shared.PDA;
using Content.Shared.StatusIcon;
using Content.Shared.StatusIcon.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.Overlays;

public sealed class ShowJobIconsSystem : EquipmentHudSystem<ShowJobIconsComponent>
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedSubdermalIdCardSystem _subdermalId = default!;

    private static readonly ProtoId<JobIconPrototype> JobIconForNoId = "JobIconNoId";

    private readonly List<EntityUid> _itemScratch = new();
    private EntityQuery<IdCardComponent> _idCardQuery;
    private EntityQuery<PdaComponent> _pdaQuery;

    public override void Initialize()
    {
        base.Initialize();

        _idCardQuery = GetEntityQuery<IdCardComponent>();
        _pdaQuery = GetEntityQuery<PdaComponent>();
        SubscribeLocalEvent<HasJobIconsComponent, GetStatusIconsEvent>(OnGetStatusIconsEvent); // Goob edit
    }

    private void OnGetStatusIconsEvent(EntityUid uid, HasJobIconsComponent _, ref GetStatusIconsEvent ev) // Goob edit
    {
        if (!IsActive)
            return;

        var iconId = JobIconForNoId;

        CollectAccessItems(uid);
        try
        {
            foreach (var item in _itemScratch)
            {
                // ID Card
                if (_idCardQuery.TryComp(item, out var id))
                {
                    iconId = id.JobIcon;
                    break;
                }

                // PDA
                if (_pdaQuery.TryComp(item, out var pda)
                    && pda.ContainedId != null
                    && _idCardQuery.TryComp(pda.ContainedId.Value, out id))
                {
                    iconId = id.JobIcon;
                    break;
                }
            }
        }
        finally
        {
            _itemScratch.Clear();
        }

        if (_prototype.Resolve(iconId, out var iconPrototype))
            ev.StatusIcons.Add(iconPrototype);
        else
            Log.Error($"Invalid job icon prototype: {iconPrototype}");
    }

    private void CollectAccessItems(EntityUid uid)
    {
        _itemScratch.Clear();

        if (TryComp<HandsComponent>(uid, out var hands))
        {
            if (_hands.TryGetActiveItem((uid, hands), out var activeHeld))
                AddAccessItem(activeHeld.Value);

            foreach (var handName in hands.SortedHands)
            {
                if (handName == hands.ActiveHandId)
                    continue;

                if (_hands.TryGetHeldItem((uid, hands), handName, out var held))
                    AddAccessItem(held.Value);
            }
        }

        if (_inventory.TryGetSlotEntity(uid, "id", out var idUid))
            AddAccessItem(idUid.Value);

        if (_inventory.TryGetSlotEntity(uid, "belt", out var beltUid))
            AddAccessItem(beltUid.Value);

        if (_subdermalId.TryGetIdCard(uid, out var idEntity))
            AddAccessItem(idEntity.Value);
    }

    private void AddAccessItem(EntityUid item)
    {
        if (!_itemScratch.Contains(item))
            _itemScratch.Add(item);
    }
}
