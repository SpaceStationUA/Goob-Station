// SPDX-License-Identifier: MIT

using Content.Client.Eui;
using Content.Shared.Cloning;
using JetBrains.Annotations;
using Robust.Client.Graphics;

namespace Content.Client.Cloning.UI
{
    [UsedImplicitly]
    public sealed class AcceptCloningEui : BaseEui
    {
        private readonly AcceptCloningWindow _window;

        public AcceptCloningEui()
        {
            _window = new AcceptCloningWindow();

            // Pirate: send the choice once. Closing with X still declines the offer.
            var choice = AcceptCloningUiButton.Deny;
            _window.DenyButton.OnPressed += _ => _window.Close();
            _window.OnClose += () => SendMessage(new AcceptCloningChoiceMessage(choice));

            _window.AcceptButton.OnPressed += _ =>
            {
                choice = AcceptCloningUiButton.Accept;
                _window.Close();
            };
        }

        public override void Opened()
        {
            IoCManager.Resolve<IClyde>().RequestWindowAttention();
            _window.OpenCentered();
        }

        public override void Closed()
        {
            _window.Close();
        }

    }
}