// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.Actions;
using Content.Client.UserInterface.Systems.Actions;
using Content.Client.UserInterface.Systems.Actions.Widgets;
using Content.IntegrationTests.Tests.Interaction;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Actions;

public sealed class ActionBarOrderTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase(false)]
    [TestCase(true)]
    public async Task DrawingKatanaRespectsLatestSlotOrder(bool rearrange)
    {
        await Client.WaitAssertion(() =>
        {
            var actions = Client.System<ActionsSystem>();
            var controller = UiMan.GetUIController<ActionUIController>();
            var bar = UiMan.GetActiveUIWidget<ActionsBar>().ActionsContainer;
            var emp = CEntMan.Spawn("ActionNinjaEmp");
            var dash = CEntMan.Spawn("ActionEnergyKatanaDash");
            var star = CEntMan.Spawn("ActionCreateThrowingStar");
            foreach (var action in new[] { emp, dash, star })
                Assert.That(actions.AddActionDirect(CPlayer, action), Is.True);

            EntityUid?[] Buttons() => bar.GetButtons().Select(button => button.Action?.Owner).Where(id => id != null).ToArray();
            var original = Buttons();
            Assert.That(original.TakeLast(3), Is.EqualTo(new[] { emp, dash, star }));
            actions.SaveActions(CPlayer);
            actions.RemoveAction(dash);

            if (rearrange)
            {
                // As in DragAction, exchange two buttons while the katana is sheathed.
                var empButton = bar.GetButtons().Single(button => button.Action?.Owner == emp);
                var starButton = bar.GetButtons().Single(button => button.Action?.Owner == star);
                controller.SetAction(empButton, star, false);
                controller.SetAction(starButton, emp);
            }

            var edited = Buttons();
            if (rearrange)
                Assert.That(edited.TakeLast(2), Is.EqualTo(new[] { star, emp }));

            Assert.That(actions.AddActionDirect(CPlayer, dash), Is.True);
            actions.LoadActions(CPlayer);
            Assert.That(Buttons(), Is.EqualTo(rearrange ? edited.Append(dash).ToArray() : original));

            foreach (var action in new[] { emp, dash, star })
            {
                actions.RemoveAction(action);
                CEntMan.DeleteEntity(action);
            }
        });
    }
}
