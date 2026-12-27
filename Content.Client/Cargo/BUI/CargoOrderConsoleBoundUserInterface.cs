// SPDX-License-Identifier: MIT

using Content.Shared.Cargo;
using Content.Client.Cargo.UI;
using Content.Shared._Pirate.Cargo; // Pirate
using Content.Shared._Pirate.Traitor; // Pirate
using Content.Goobstation.Shared.Economy; // Goob
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Events;
using Content.Shared.Cargo.Prototypes;
using Content.Shared.IdentityManagement;
using Robust.Client.GameObjects;
using Robust.Client.Player;
using Robust.Shared.Utility;
using Robust.Shared.Prototypes;
using static Robust.Client.UserInterface.Controls.BaseButton;

namespace Content.Client.Cargo.BUI
{
    public sealed class CargoOrderConsoleBoundUserInterface : BoundUserInterface
    {
        private readonly SharedCargoSystem _cargoSystem;

        [ViewVariables]
        private CargoConsoleMenu? _menu;

        /// <summary>
        /// This is the separate popup window for individual orders.
        /// </summary>
        [ViewVariables]
        private CargoConsoleOrderMenu? _orderMenu;

        [ViewVariables]
        public string? AccountName { get; private set; }

        [ViewVariables]
        public int BankBalance { get; private set; }

        [ViewVariables]
        public int OrderCapacity { get; private set; }

        [ViewVariables]
        public int OrderCount { get; private set; }

        /// <summary>
        /// Currently selected product
        /// </summary>
        [ViewVariables]
        private CargoProductPrototype? _product;

        public CargoOrderConsoleBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
        {
            _cargoSystem = EntMan.System<SharedCargoSystem>();
        }

        protected override void Open()
        {
            base.Open();

            var spriteSystem = EntMan.System<SpriteSystem>();
            var dependencies = IoCManager.Instance!;
            _menu = new CargoConsoleMenu(Owner, EntMan, dependencies.Resolve<IPrototypeManager>(), spriteSystem);
            var localPlayer = dependencies.Resolve<IPlayerManager>().LocalEntity;
            var description = new FormattedMessage();

            string orderRequester;

            if (EntMan.EntityExists(localPlayer))
                orderRequester = Identity.Name(localPlayer.Value, EntMan);
            else
                orderRequester = string.Empty;

            _orderMenu = new CargoConsoleOrderMenu();

            _menu.OnClose += Close;

            _menu.OnItemSelected += (args) =>
            {
                if (args.Button.Parent?.Parent is not CargoProductRow row || row.Product == null) // Goobstation, Pirate
                    return;

                description.Clear();
                description.PushColor(Color.White); // Rich text default color is grey
                if (row.MainButton.ToolTip != null)
                    description.AddText(row.MainButton.ToolTip);

                _orderMenu.Description.SetMessage(description);
                _product = row.Product;
                _orderMenu.ProductName.Text = row.ProductName.Text;
                _orderMenu.PointCost.Text = row.PointCost.Text;
                _orderMenu.Requester.Text = orderRequester;
                _orderMenu.Reason.Text = "";
                _orderMenu.Amount.Value = 1;

                // Pirate
                _orderMenu.PersonalButton.Visible = PersonalCargoOrderMessage.IsAvailable(row.Product);
                _orderMenu.PersonalButton.Text = Loc.GetString("pirate-cargo-personal-button", ("cost", _menu.UnitPrice(row.Product)));
                _orderMenu.OpenCentered();
            };
            _menu.OnOrderApproved += ApproveOrder;
            _menu.OnOrderCanceled += RemoveOrder;
            _menu.OnRansomPurchase += ent => SendMessage(new RansomPurchaseMessage(ent)); // Pirate
            // Pirate
            _orderMenu.Amount.ValueChanged += _ => _orderMenu.PersonalButton.Disabled = _orderMenu.Amount.Value != 1;
            _orderMenu.PersonalButton.OnPressed += _ =>
            {
                if (_product == null || _orderMenu.Amount.Value != 1)
                    return;

                SendMessage(new PersonalCargoOrderMessage(_product.ID, _menu.UnitPrice(_product)));
                _orderMenu.Close();
            };
            _orderMenu.SubmitButton.OnPressed += (_) =>
            {
                if (AddOrder())
                {
                    _orderMenu.Close();
                }
            };

            _orderMenu.PrepayButton.Visible = !EntMan.HasComponent<PersonalOrderConsoleComponent>(Owner); // Goob
            _orderMenu.PrepayButton.OnPressed += _ => // Goob
            {
                if (AddOrder(true))
                    _orderMenu.Close();
            };

            _menu.OnAccountAction += (account, amount) =>
            {
                SendMessage(new CargoConsoleWithdrawFundsMessage(account, amount));
            };

            _menu.OnToggleUnboundedLimit += _ =>
            {
                SendMessage(new CargoConsoleToggleLimitMessage());
            };

            _menu.OpenCentered();
        }

        private void Populate(List<CargoOrderData> orders)
        {
            if (_menu == null)
                return;

            _menu.PopulateProducts();
            _menu.PopulateCategories();
            _menu.PopulateOrders(orders);
            _menu.PopulateAccountActions();
        }

        protected override void UpdateState(BoundUserInterfaceState state)
        {
            base.UpdateState(state);

            if (state is not CargoConsoleInterfaceState cState || !EntMan.TryGetComponent<CargoOrderConsoleComponent>(Owner, out var orderConsole))
                return;
            var station = EntMan.GetEntity(cState.Station);

            OrderCapacity = cState.Capacity;
            OrderCount = cState.Count;
            BankBalance = _cargoSystem.GetBalanceFromAccount(station, orderConsole.Account);

            AccountName = cState.Name;

            if (_menu == null)
                return;

            _menu.ProductCatalogue = cState.Products;
            // Pirate: a price change may arrive while the order popup is open.
            _menu.Surge = cState.Surge;
            if (_product != null && _orderMenu is { IsOpen: true })
            {
                var price = _menu.UnitPrice(_product);
                _orderMenu.PointCost.Text = Loc.GetString("cargo-console-menu-points-amount", ("amount", price.ToString()));
                _orderMenu.PersonalButton.Text = Loc.GetString("pirate-cargo-personal-button", ("cost", price));
            }


            _menu?.UpdateStation(station);
            _menu?.UpdateDestinations(cState.Destinations); // Pirate
            Populate(cState.Orders);
            _menu?.UpdateRansoms(cState.Ransoms, BankBalance); // Pirate
        }

        protected override void ReceiveMessage(BoundUserInterfaceMessage message) // Goob
        {
            if (message is PersonalOrderBalanceMessage balance)
                _menu?.GoobSetPersonalBalance(balance);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (!disposing)
                return;

            _menu?.Dispose();
            _orderMenu?.Dispose();
        }

        private bool AddOrder(bool goobPrepay = false) // Goob
        {
            var orderAmt = _orderMenu?.Amount.Value ?? 0;
            if (orderAmt < 1 || orderAmt > OrderCapacity)
            {
                return false;
            }

            SendMessage(new CargoConsoleAddOrderMessage(
                _orderMenu?.Requester.Text ?? "",
                _orderMenu?.Reason.Text ?? "",
                _product?.ID ?? "",
                orderAmt) { GoobPrepay = goobPrepay }); // Goob

            return true;
        }

        private void RemoveOrder(ButtonEventArgs args)
        {
            if (args.Button.Parent?.Parent?.Parent is not CargoOrderRow row || row.Order == null) // Goobstation
                return;

            SendMessage(new CargoConsoleRemoveOrderMessage(row.Order.OrderId));
        }

        private void ApproveOrder(ButtonEventArgs args)
        {
            if (args.Button.Parent?.Parent?.Parent is not CargoOrderRow row || row.Order == null) // Goobstation
                return;

            // Pirate: the server checks the paying department's limit. OrderCount is for this console's account.
            if (_menu?.SelectedDestination is { } selected)
                SendMessage(new CargoConsoleApproveOrderMessage(row.Order.OrderId, selected));
        }
    }
}
