using Content.Client._Funkystation.VendingMachines.UI;
using Content.Client.VendingMachines;
using Content.Shared.Access.Systems;
using Content.Shared.VendingMachines;
using Content.Shared._Funkystation.VendingMachines;
using JetBrains.Annotations;
using Robust.Client.Player;
using Robust.Client.UserInterface;
using System.Linq;
using Content.Goobstation.Shared.Economy; // Goob

namespace Content.Client._Funkystation.VendingMachines;

[UsedImplicitly]
public sealed class VendingMachineKeypadBoundUserInterface(EntityUid owner, Enum uiKey)
    : BoundUserInterface(owner, uiKey), IVendingMachineBoundUi
{
    [ViewVariables]
    private VendingMachineKeypadMenu? _menu;

    [ViewVariables]
    private List<VendingMachineInventoryEntry> _cachedInventory = new();

    [ViewVariables]
    private double _priceMultiplier;
    [ViewVariables]
    private int _credits;

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindowCenteredLeft<VendingMachineKeypadMenu>();
        _menu.VendingMachineOwner = Owner;
        _menu.User = IoCManager.Resolve<IPlayerManager>().LocalSession?.AttachedEntity;
        _menu.Title = EntMan.GetComponent<MetaDataComponent>(Owner).EntityName;
        _menu.OnCodeEntered += OnCodeEntered;
        _menu.OnAudioPlayed += OnAudioPlayed;
        _menu.GoobGetPrice = GoobGetPrice; // Goob
        _menu.OnWithdraw += OnWithdraw;
        Refresh();
    }

    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);

        if (state is not VendingMachineInterfaceState newState)
            return;

        _cachedInventory = newState.Inventory;
        _priceMultiplier = newState.PriceMultiplier;
        _credits = newState.Credits;

        Refresh();
    }

    private int? GoobGetPrice(VendingMachineInventoryEntry entry) // Goob
    {
        if (!EntMan.TryGetComponent<VendingPriceComponent>(Owner, out var pricing))
            return null;

        return entry.Type == InventoryType.Regular ? pricing.Prices.GetValueOrDefault(entry.ID) : 0;
    }

    private void GoobUpdatePricing() // Goob
    {
        var credits = EntMan.TryGetComponent<CashCreditComponent>(Owner, out var cash) ? cash.Credit : _credits;
        _menu?.SetCredits(credits, _priceMultiplier);
        _menu?.GoobSetPricing(EntMan.HasComponent<VendingPriceComponent>(Owner));
    }

    public void Refresh()
    {
        var enabled = EntMan.TryGetComponent(Owner, out VendingMachineComponent? bendy) && !bendy.Ejecting;

        GoobUpdatePricing(); // Goob
        _menu?.Populate(_cachedInventory, enabled);
    }

    public void UpdateAmounts()
    {
        var enabled = EntMan.TryGetComponent(Owner, out VendingMachineComponent? bendy) && !bendy.Ejecting;

        GoobUpdatePricing(); // Goob
        _menu?.UpdateAmounts(_cachedInventory, enabled);
    }

    private void OnWithdraw(VendingMachineWithdrawMessage message)
    {
        if (EntMan.HasComponent<CashCreditComponent>(Owner))
            SendMessage(new CashCreditEjectMessage());
        else
            SendPredictedMessage(message);
    }

    private void OnAudioPlayed(VendingMachineKeypadSound type, float pitch)
    {
        SendMessage(new VendingMachineKeypadAudioMessage(type, pitch));
    }

    private VendingMachineCodeResult OnCodeEntered(int slotIndex)
    {
        var selectedItem = _cachedInventory.ElementAtOrDefault(slotIndex);

        if (selectedItem == null)
            return VendingMachineCodeResult.Error;

        var playerManager = IoCManager.Resolve<IPlayerManager>();
        if (playerManager.LocalSession?.AttachedEntity is { } player)
        {
            var accessSystem = EntMan.System<AccessReaderSystem>();
            if (!accessSystem.IsAllowed(player, Owner))
            {
                return VendingMachineCodeResult.NoAccess;
            }
        }

        _menu?.PlayVendAnimation(slotIndex);

        SendPredictedMessage(new VendingMachineEjectMessage(selectedItem.Type, selectedItem.ID));
        return VendingMachineCodeResult.Success;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (!disposing)
            return;

        if (_menu == null)
            return;

        _menu.OnCodeEntered -= OnCodeEntered;
        _menu.OnAudioPlayed -= OnAudioPlayed;
        _menu.OnWithdraw -= OnWithdraw;
        _menu.OnClose -= Close;
        _menu.Close();
    }
}
