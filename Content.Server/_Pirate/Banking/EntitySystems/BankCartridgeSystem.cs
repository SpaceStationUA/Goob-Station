using Content.Goobstation.Shared.Economy;
using Content.Goobstation.Shared.GuestPass;
using Content.Server.CartridgeLoader;
using Content.Shared.CartridgeLoader;
using Content.Shared._Pirate.Banking;
using Content.Shared.PDA;

namespace Content.Server._Pirate.Banking;

public sealed class BankCartridgeSystem : EntitySystem
{
    [Dependency] private readonly CartridgeLoaderSystem? _cartridgeLoaderSystem = default!;
    [Dependency] private readonly BankCardSystem _bankCardSystem = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BankCartridgeComponent, CartridgeMessageEvent>(OnUiMessage);
        SubscribeLocalEvent<BankCartridgeComponent, CartridgeUiReadyEvent>(OnUiReady);
        SubscribeLocalEvent<BankCartridgeComponent, CartridgeAddedEvent>(OnInstall);
        SubscribeLocalEvent<BankCartridgeComponent, CartridgeRemovedEvent>(OnRemove);
    }

    private void OnRemove(EntityUid uid, BankCartridgeComponent component, CartridgeRemovedEvent args)
    {
        component.Loader = null;
    }

    private void OnInstall(EntityUid uid, BankCartridgeComponent component, CartridgeAddedEvent args)
    {
        component.Loader = args.Loader;
    }

    private void OnAccountLink(EntityUid uid, BankCartridgeComponent component, BankAccountLinkMessage args)
    {
        if (!_bankCardSystem.TryGetAccount(args.AccountId, out var account) || args.Pin != account.AccountPin ||
            account.CommandBudgetAccount)
        {
            component.AccountLinkResult = Loc.GetString("bank-program-ui-link-error");
            return;
        }

        component.AccountLinkResult = Loc.GetString("bank-program-ui-link-success");

        if (args.AccountId != component.AccountId)
        {
            if (component.AccountId != null &&
                _bankCardSystem.TryGetAccount(component.AccountId.Value, out var oldAccount) &&
                oldAccount.CartridgeUid != null &&
                GetEntity(oldAccount.CartridgeUid.Value) == uid)
                oldAccount.CartridgeUid = null;

            UnlinkWallet(account);
            account.CartridgeUid = GetNetEntity(uid);
            component.AccountId = args.AccountId;
        }

        if (!TryComp(GetEntity(args.LoaderUid), out PdaComponent? pda)
            || pda.ContainedId is not { } id
            || !_bankCardSystem.CanLinkCard(account, id))
            return;

        _bankCardSystem.LinkCard(account, id);
    }

    public void UnlinkWallet(BankAccount account)
    {
        if (account.CartridgeUid is not { } cartridge)
            return;

        account.CartridgeUid = null;
        var previous = GetEntity(cartridge);
        if (!TryComp<BankCartridgeComponent>(previous, out var component) || component.AccountId != account.AccountId)
            return;

        component.AccountId = null;
        component.AccountLinkResult = string.Empty;
        UpdateUiState(previous);
    }

    private void OnUiReady(EntityUid uid, BankCartridgeComponent component, CartridgeUiReadyEvent args)
    {
        UpdateUiState(uid, args.Loader, component);
    }

    private void OnUiMessage(EntityUid uid, BankCartridgeComponent component, CartridgeMessageEvent args)
    {
        if (args is BankAccountLinkMessage message)
            OnAccountLink(uid, component, message);

        UpdateUiState(uid, GetEntity(args.LoaderUid), component);
    }

    private void UpdateUiState(EntityUid cartridgeUid, EntityUid loaderUid, BankCartridgeComponent? component = null)
    {
        if (!Resolve(cartridgeUid, ref component))
            return;

        var accountLinkMessage = Loc.GetString("bank-program-ui-link-program") + '\n';
        if (TryComp(loaderUid, out PdaComponent? pda) && pda.ContainedId.HasValue)
        {
            var id = pda.ContainedId.Value;
            if (HasComp<GuestPassComponent>(id))
                accountLinkMessage += Loc.GetString("bank-program-ui-link-guest-pass");
            else if (TryComp<BankCardComponent>(id, out var bankCard) && bankCard.AccountId is { } number)
                accountLinkMessage += Loc.GetString("bank-program-ui-link-id-card-linked", ("account", number));
            else
                accountLinkMessage += Loc.GetString("bank-program-ui-link-id-card");
        }
        else
        {
            accountLinkMessage += Loc.GetString("bank-program-ui-link-no-id-card");
        }

        var state = new BankCartridgeUiState
        {
            AccountLinkResult = component.AccountLinkResult,
            AccountLinkMessage = accountLinkMessage
        };

        if (component.AccountId != null && _bankCardSystem.TryGetAccount(component.AccountId.Value, out var account))
        {
            state.Balance = account.Balance;
            state.Arrested = account.Arrested;
            state.AccountId = account.AccountId;
            state.OwnerName = account.Name;
            state.Transactions = account.Transactions.ToArray();
            if (TryComp<StationEconomyComponent>(account.PayrollStation, out var economy))
            {
                state.LastPaycheck = account.LastPaycheck;
                state.NextPayday = economy.NextPayday;
            }
        }
        _cartridgeLoaderSystem?.UpdateCartridgeUiState(loaderUid, state);
    }

    public void UpdateUiState(EntityUid cartridgeUid)
    {
        if (!TryComp(cartridgeUid, out BankCartridgeComponent? component) || component.Loader == null)
            return;

        UpdateUiState(cartridgeUid, component.Loader.Value, component);
    }
}
