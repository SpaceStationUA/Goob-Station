// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Construction;
using Content.Client.Construction.UI;
using Content.Client.Guidebook.Controls;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Construction.Prototypes;
using Content.Shared.Stacks;
using Robust.Client.Placement;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.CrewQuality;

[TestFixture]
public sealed class CrewMenusTest
{
    [Test]
    public async Task ConstructionButtonsFitAfterResizingTheMenu()
    {
        await using var pair = await PoolManager.GetServerClient();
        await pair.Client.WaitAssertion(() =>
        {
            using var menu = new ConstructionMenu();
            menu.SetRecipeInfo("supplybot", "Доставляє вантаж!", null, false, true);
            var split = menu.FindControl<SplitContainer>("RecipeSplit");
            var save = menu.FindControl<Button>("SavePlan");
            var favorite = menu.FindControl<Button>("FavoriteButton");
            var clear = menu.FindControl<Button>("ClearButton");

            // Headless fonts lack glyph metrics. Reserve space for the Ukrainian button captions.
            menu.FindControl<Button>("LoadPlan").MinWidth = 146;
            save.MinWidth = 150;
            menu.FindControl<Button>("MenuGridViewButton").MinWidth = 122;
            favorite.MinWidth = 184;
            menu.FindControl<Button>("EraseButton").MinWidth = 180;
            clear.MinWidth = 110;

            void CheckLayout(Vector2 size)
            {
                menu.SetSize = size;
                menu.Measure(size);
                menu.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
                var right = menu.Contents.GlobalPosition.X + menu.Contents.Width;
                Assert.That(save.GlobalPosition.X + save.Width, Is.LessThanOrEqualTo(menu.RecipeStepList.GlobalPosition.X));
                Assert.That(favorite.GlobalPosition.X + favorite.Width, Is.LessThanOrEqualTo(right));
                Assert.That(clear.GlobalPosition.X + clear.Width, Is.LessThanOrEqualTo(right));
            }

            CheckLayout(menu.SetSize);
            CheckLayout(new Vector2(960, 450));
            split.SplitCenter = 540;
            CheckLayout(menu.SetSize);
            CheckLayout(menu.MinSize);
        });
        await pair.CleanReturnAsync();
    }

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

public sealed class CrewPlanPlacementTest : InteractionTest
{
    [Test]
    public async Task APlanPlacesOneNonRotatableGhostPerLocation()
    {
        await Client.WaitAssertion(() =>
        {
            var placement = (PlacementManager) Client.ResolveDependency<IPlacementManager>();
            var plan = new ConstructionPlan();
            plan.Entries.Add(new("PirateGlassDryingRack", Vector2.Zero, Direction.East));
            var origin = CEntMan.GetComponent<TransformComponent>(CPlayer).Coordinates;
            try
            {
                Assert.That(CConSys.BeginPlan(plan), Is.True);
                Assert.That(placement.CurrentMode, Is.TypeOf<PiratePlanPlacementMode>());
                Assert.That(placement.CurrentMode!.HasLineMode || placement.CurrentMode.HasGridMode, Is.False);
                placement.Direction = Direction.North;
                Assert.That(placement.Hijack!.HijackPlacementRequest(origin), Is.True);
                Assert.That(placement.Hijack.HijackPlacementRequest(origin), Is.True);
                var saved = CConSys.SavePlan("Бар");
                Assert.That(saved, Is.Not.Null);
                Assert.That(saved!.Entries, Has.Count.EqualTo(1));
                Assert.That(saved.Entries[0].Recipe, Is.EqualTo("PirateGlassDryingRack"));
                Assert.That(saved.Entries[0].Direction, Is.EqualTo(Direction.South));
            }
            finally
            {
                placement.Clear();
                placement.Direction = Direction.South;
                CConSys.ClearAllGhosts();
            }
        });
    }
}
