// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Client.Stylesheets;
using Content.Goobstation.Client.VoiceChat.UI;
using Content.Goobstation.UIKit.UserInterface.Lobby;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.VoiceChat;

public sealed class VoiceChatConnectPanelTest
{
    [Test]
    public async Task PhoneAddressAndCodeFitWhenResizingTheReader()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Client.WaitAssertion(() =>
        {
            using var panel = new VoiceChatConnectPanel();
            var controls = Descendants(panel).ToArray();
            var buttons = controls.OfType<Button>().ToArray();
            Assert.That(buttons, Has.Length.EqualTo(2));
            var address = controls.OfType<Label>().Single(label => label.HasStyleClass(HullStyleClasses.FactValue));
            var code = controls.OfType<Label>().Single(label => label.HasStyleClass(StyleClass.LabelHeadingBigger));

            // Headless fonts have no glyph metrics. Reserve space for the Ukrainian captions and phone details.
            buttons[0].MinSize = new Vector2(220, 32);
            buttons[1].MinSize = new Vector2(244, 32);
            address.MinSize = new Vector2(260, 20);
            code.MinSize = new Vector2(160, 32);

            foreach (var (width, shouldWrap) in new[] { (580, true), (450, true), (900, false) })
            {
                panel.Measure(new Vector2(width, float.PositiveInfinity));
                panel.Arrange(UIBox2.FromDimensions(0, 0, width, panel.DesiredSize.Y));
                var belowButtons = address.GlobalPosition.Y >= buttons[1].GlobalPosition.Y + buttons[1].Height;
                Assert.That(belowButtons, Is.EqualTo(shouldWrap), $"Phone layout at width {width}");

                foreach (var control in new Control[] { buttons[0], buttons[1], address, code })
                {
                    var offset = control.GlobalPosition - panel.GlobalPosition;
                    Assert.That(offset.X, Is.GreaterThanOrEqualTo(0));
                    Assert.That(offset.X + control.Width, Is.LessThanOrEqualTo(width));
                    Assert.That(offset.Y + control.Height, Is.LessThanOrEqualTo(panel.Height));
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    private static IEnumerable<Control> Descendants(Control root) =>
        root.Children.SelectMany(child => Descendants(child).Prepend(child));
}
