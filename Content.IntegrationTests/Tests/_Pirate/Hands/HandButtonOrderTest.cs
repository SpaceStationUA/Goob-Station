// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.UserInterface.Systems.Hotbar.Widgets;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Hands.Components;

namespace Content.IntegrationTests.Tests._Pirate.Hands;

public sealed class HandButtonOrderTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(false)]
    [TestCase(true)]
    public async Task RestoredRightHandMatchesItsStatusPanel(bool extraHand)
    {
        var hands = Hands!.Hands;
        var right = hands.Single(pair => pair.Value.Location == HandLocation.Right).Key;
        var left = hands.Single(pair => pair.Value.Location == HandLocation.Left).Key;
        const string middle = "extra-hand";

        await Server.WaitPost(() => HandSys.RemoveHand(SPlayer, right));
        await AssertButtons(left);

        await Server.WaitPost(() =>
        {
            if (extraHand)
                HandSys.AddHand(SPlayer, middle, HandLocation.Middle);
            HandSys.AddHand(SPlayer, right, HandLocation.Right);
        });

        if (extraHand)
        {
            await AssertButtons(left, middle, right);
            await Server.WaitPost(() => HandSys.RemoveHand(SPlayer, middle));
        }

        await AssertButtons(right, left);
    }

    private async Task AssertButtons(params string[] slots)
    {
        await RunTicks(5);
        await Client.WaitAssertion(() =>
        {
            var container = UiMan.GetActiveUIWidget<HotbarGui>().HandContainer;
            var buttons = container.GetButtons().ToArray();
            Assert.That(buttons.Select(button => button.SlotName), Is.EqualTo(slots));
            foreach (var button in buttons)
                Assert.That(container.GetButton(button.SlotName), Is.SameAs(button));
        });
    }
}
