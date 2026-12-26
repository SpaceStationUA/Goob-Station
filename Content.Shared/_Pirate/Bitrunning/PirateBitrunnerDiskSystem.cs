using Content.Shared.Actions;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Popups;
using Content.Shared.Storage;
using Content.Shared.Storage.EntitySystems;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Bitrunning;

public sealed class PirateBitrunnerDiskSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly SharedStorageSystem _storage = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunnerDiskComponent, UseInHandEvent>(OnUseInHand);
    }

    private void OnUseInHand(Entity<PirateBitrunnerDiskComponent> ent, ref UseInHandEvent args)
    {
        var disk = ent.Comp;
        if (args.Handled || disk.Choices.Count == 0)
            return;

        args.Handled = true;
        if (_net.IsClient)
            return;

        disk.Selected = (disk.Selected + 1) % disk.Choices.Count;
        var selection = _prototypes.Index(disk.Choices[disk.Selected]).Name;
        var message = Loc.GetString("pirate-bitrunner-disk-selected", ("selection", selection));
        _metaData.SetEntityDescription(ent.Owner, message);
        _popup.PopupEntity(message, args.User, args.User);
    }

    // Only inspect carried items on connection. The physical disks stay on the station.
    public void LoadAvatarGear(EntityUid user, EntityUid avatar)
    {
        if (_net.IsClient)
            return;

        var programs = new HashSet<EntProtoId>();
        var gearDisks = new HashSet<EntityUid>();
        _inventory.TryGetSlotEntity(avatar, "back", out var backpack);

        foreach (var held in _hands.EnumerateHeld(user))
            LoadItem(held);

        var slots = _inventory.GetSlotEnumerator(user);
        while (slots.NextItem(out var item))
            LoadItem(item);

        void LoadItem(EntityUid item)
        {
            if (TryComp<StorageComponent>(item, out var storage))
            {
                foreach (var child in storage.Container.ContainedEntities)
                    LoadItem(child);
            }

            if (!TryComp<PirateBitrunnerDiskComponent>(item, out var disk) ||
                disk.Selected < 0 || disk.Selected >= disk.Choices.Count)
                return;

            var choice = disk.Choices[disk.Selected];
            if (disk.IsProgram)
            {
                if (programs.Add(choice))
                    _actions.AddAction(avatar, choice);
                return;
            }

            // Each physical gear disk supplies one item, even for identical selections.
            if (!gearDisks.Add(item))
                return;

            var gear = SpawnAttachedTo(choice, Transform(avatar).Coordinates);
            if (backpack is not { } bag || !HasComp<StorageComponent>(bag) ||
                !_storage.Insert(bag, gear, out _, playSound: false))
                _hands.TryPickupAnyHand(avatar, gear);
        }
    }
}
