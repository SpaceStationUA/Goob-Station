// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Goobstation.Client.Guidebook.Controls;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Guidebook;

[TestFixture]
public sealed class MealGuideTest
{
    [Test]
    public async Task UsedInLinkPreservesQuotedDishName()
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
                using var meal = new GuideMealEmbed();
                Assert.That(meal.TryParseTag(new() { ["Recipe"] = "MealAssemblePickle" }, out _), Is.True);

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
