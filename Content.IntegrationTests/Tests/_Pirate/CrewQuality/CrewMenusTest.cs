// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Construction;
using Content.Client.Construction.UI;
using Content.Client.Guidebook.Controls;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Stacks;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.CrewQuality;

[TestFixture]
public sealed class CrewMenusTest
{
    [Test]
    public async Task ShortcutsHaveReachableRecipesAndMenuControls()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var prototypes = client.ResolveDependency<IPrototypeManager>();
            var construction = client.System<ConstructionSystem>();
            foreach (var (stack, recipes) in ConstructionSystem.Shortcuts)
            {
                Assert.That(prototypes.HasIndex<StackPrototype>(stack), Is.True, stack);
                foreach (var id in recipes)
                {
                    var recipe = prototypes.Index<ConstructionPrototype>(id);
                    Assert.That(recipe.Hide || recipe.Abstract, Is.False, id);
                    Assert.That(construction.TryGetRecipePrototype(id, out var result), Is.True, id);
                    Assert.That(prototypes.HasIndex<EntityPrototype>(result!), Is.True, id);
                }
            }

            using var menu = new ConstructionMenu();
            Assert.That(menu.FindControl<Button>("SavePlan").Disabled, Is.False);
            Assert.That(menu.FindControl<Button>("LoadPlan").Disabled, Is.False);
            using var guide = new GuidebookWindow();
            Assert.That(guide.FindControl<Button>("ToggleBookmark").Disabled, Is.True);
            Assert.That(guide.FindControl<ItemList>("GuideResults").Visible, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
