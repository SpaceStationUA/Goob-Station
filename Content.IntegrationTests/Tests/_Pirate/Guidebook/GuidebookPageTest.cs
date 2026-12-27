// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Client.Guidebook;
using Content.Client.Guidebook.Richtext;
using Content.Goobstation.Client.Guidebook.Controls;
using Content.Shared.Guidebook;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Guidebook;

[TestFixture]
public sealed class GuidebookPageTest
{
    [Test]
    public async Task AltarGuideShowsText()
    {
        await using var pair = await PoolManager.GetServerClient();
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            using var page = new Document();
            var parser = client.ResolveDependency<DocumentParsingManager>();
            Assert.That(parser.TryAddMarkup(page, new ProtoId<GuideEntryPrototype>("AltarsGolemancy")), Is.True);
            var document = page.Children.OfType<Document>().Single();
            Assert.That(document.Children.OfType<RichTextLabel>().Any(label => !string.IsNullOrWhiteSpace(label.Text)), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CookingBasicsPreservesQuotedDishLink()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var loc = client.ResolveDependency<ILocalizationManager>();
            var previous = loc.DefaultCulture;
            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                using var page = new Document();
                var parser = client.ResolveDependency<DocumentParsingManager>();
                Assert.That(parser.TryAddMarkup(page, new ProtoId<GuideEntryPrototype>("CookingBasicsRecipes")), Is.True);

                // The parser can return true with an error control in place of the entire group.
                var document = page.Children.OfType<Document>().Single();
                var group = document.Children.OfType<GuideMealGroupEmbed>().Single();
                var meal = group.Children.OfType<GuideMealEmbed>().Single(m => m.RepresentedPrototype?.ID == "FoodPickle");
                var name = client.ProtoMan.Index<EntityPrototype>("FoodBurgerSuper").Name;
                var uses = meal.FindControl<RichTextLabel>("UsedInLabel");
                var burgers = uses.Nodes
                    .Where(node => node.Name == "textlink" && node.Attributes["link"].StringValue == "BurgerRecipes")
                    .Select(node => node.Value.StringValue);
                Assert.That(burgers, Does.Contain(name));
            }
            finally
            {
                loc.SetCulture(previous!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
