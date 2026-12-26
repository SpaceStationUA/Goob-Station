// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using System.Numerics;
using Content.Client.Options.UI.Tabs;
using Content.Goobstation.Client.ServerCurrency.UI;
using Content.Goobstation.Client.SetSelector;
using Content.Goobstation.Common.ServerCurrency;
using Content.Goobstation.Shared.SetSelector;
using Content.Shared.Localizations;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.CrewQuality;

[TestFixture]
public sealed class UkrainianMenusTest
{
    [Test]
    public async Task UkrainianLabelsFitAtMinimumWidth()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var loc = client.ResolveDependency<ILocalizationManager>();
            var previous = loc.DefaultCulture;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var currency = client.ResolveDependency<ICommonCurrencyManager>();
                Assert.That(currency.Stringify(21), Is.EqualTo("21 войдкоїн"));
                Assert.That(currency.Stringify(22), Is.EqualTo("22 войдкоїни"));
                Assert.That(currency.Stringify(12), Is.EqualTo("12 войдкоїнів"));
                Assert.That(loc.GetString("pirate-discord-currency-gift", ("amount", 22)), Does.Contain("22 войдкоїни"));
                Assert.That(ContentLocalizationManager.FormatList(["А", "Б", "В"]), Is.EqualTo("А, Б і В"));
                Assert.That(ContentLocalizationManager.FormatListToOr(["А", "Б"]), Is.EqualTo("А або Б"));

                CheckCurrencyWindow();
                CheckSetSelector(client.ProtoMan.Index<SelectableSetPrototype>("ThiefCommunicatorSet"));
                CheckKeyBindings();
            }
            finally
            {
                loc.SetCulture(previous!);
            }
        });
        await pair.CleanReturnAsync();
    }

    private static void CheckCurrencyWindow()
    {
        using var shop = new CurrencyWindow();
        var listings = shop.FindControl<BoxContainer>("TokenListingsContainer");
        var buttons = listings.Children.OfType<Button>().ToArray();
        Assert.That(buttons, Is.Not.Empty);
        // Headless fonts have no glyph advances. Reserve the measured price width plus button padding.
        shop.FindControl<Button>("GiftButton").MinWidth = 132;
        Layout(shop, shop.SetSize);
        foreach (var button in buttons)
        {
            Assert.That(button.Text, Does.Contain("войдкоїнів"));
            Assert.That(button.Width, Is.GreaterThanOrEqualTo(375));
        }

        Assert.That(shop.FindControl<Button>("GiftButton").Rect.Right, Is.LessThanOrEqualTo(shop.Contents.Width));
    }

    private static void CheckSetSelector(SelectableSetPrototype set)
    {
        foreach (var selected in new[] { false, true })
        {
            // Detached windows have no UI tick to propagate layout changes after the rows are replaced.
            using var menu = new SetSelectorMenu();
            // Use a full localized paragraph in the title slot to exercise the worst case.
            var info = new SelectableSetInfo(set.Description, set.Description, set.Sprite, selected);
            menu.UpdateState(new SetSelectorBoundUserInterfaceState(new() { [0] = info }, 1));
            var row = menu.FindControl<BoxContainer>("SetsGrid").Children.OfType<SelectableSet>().Single();
            var title = row.FindControl<RichTextLabel>("SetName");
            title.MinHeight = 44; // Reserve two lines with headless fonts.
            menu.ApproveButton.MinSize = new Vector2(150, 32);
            Layout(menu, menu.MinSize);
            Assert.That(title.Width, Is.Positive);
            Assert.That(title.Rect.Right, Is.LessThanOrEqualTo(row.SetButton.Rect.Left));
            Assert.That(row.SetButton.Width, Is.GreaterThanOrEqualTo(130));
            Assert.That(menu.ApproveButton.Disabled, Is.EqualTo(!selected));
            Assert.That(menu.ApproveButton.GlobalPosition.Y + menu.ApproveButton.Height, Is.LessThanOrEqualTo(menu.Height));
        }
    }

    private static void CheckKeyBindings()
    {
        using var tab = new KeyRebindTab();
        var rows = tab.FindControl<BoxContainer>("KeybindsContainer");
        var bindings = rows.Children.SelectMany(row => row.Children).OfType<BoxContainer>()
            .Where(box => box.Children.OfType<RichTextLabel>().Any())
            .ToArray();
        Assert.That(bindings, Is.Not.Empty);
        foreach (var row in bindings)
        {
            var name = row.Children.OfType<RichTextLabel>().Single();
            name.MinSize = new Vector2(name.MaxWidth, 44);
            row.Children.OfType<Button>().Single().MinWidth = 100;
        }

        // Leave room for the window frame, tabs and the scrollbar.
        Layout(tab, new Vector2(750, 400));
        foreach (var row in bindings)
        {
            var name = row.Children.OfType<RichTextLabel>().Single();
            Assert.That(name.Width, Is.EqualTo(name.MaxWidth));
            Assert.That(name.Rect.Right, Is.LessThanOrEqualTo(row.Children[2].Rect.Left));
            Assert.That(row.Children.Last().Rect.Right, Is.LessThanOrEqualTo(row.Width));
            Assert.That(row.Children.Last().GlobalRect.Right, Is.LessThanOrEqualTo(tab.GlobalRect.Right));
        }
    }

    private static void Layout(Control control, Vector2 size)
    {
        control.Measure(size);
        control.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
    }
}
