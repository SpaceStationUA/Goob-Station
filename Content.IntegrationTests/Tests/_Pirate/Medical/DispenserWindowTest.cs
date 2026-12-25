// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Chemistry.UI;
using Content.Client.UserInterface.Controls;
using Content.Goobstation.Client.Chemistry.UI;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

public sealed class DispenserWindowTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task RestoredDispenserFitsTheCurrentScreen(bool energy)
    {
        // Both dispenser windows resolve the client's audio system on construction.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        await pair.Client.WaitAssertion(() =>
        {
            using var root = new LayoutContainer();
            var size = new Vector2(1280, 900);
            root.Measure(size);
            root.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
            using FancyWindow window = energy ? new EnergyReagentDispenserWindow() : new ReagentDispenserWindow();
            root.AddChild(window);
            var saved = new Vector2(100, 40);
            LayoutContainer.SetPosition(window, saved);
            var original = window.SetSize;
            ReagentDispenserRecipeUiHelper.FitDispenserWindow(window);
            Assert.That(window.Position, Is.EqualTo(saved));
            Assert.That(window.SetSize, Is.EqualTo(original));

            size = new Vector2(1024, 600);
            root.Measure(size);
            root.Arrange(UIBox2.FromDimensions(Vector2.Zero, size));
            LayoutContainer.SetPosition(window, new Vector2(1100, -140));
            ReagentDispenserRecipeUiHelper.FitDispenserWindow(window);
            Assert.That(window.Position, Is.EqualTo(new Vector2(size.X - original.X, 0)));
            Assert.That(window.SetSize, Is.EqualTo(new Vector2(original.X, size.Y)));
        });
        await pair.CleanReturnAsync();
    }
}
