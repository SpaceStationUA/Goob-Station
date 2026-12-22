// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Client.Store.UI;
using Content.Goobstation.Server.Changeling.GameTicking.Rules;
using Content.Goobstation.UIKit.UserInterface.Controls.NodeTree;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Antag;
using Content.Shared.Actions;
using Content.Shared.FixedPoint;
using Content.Shared.Implants;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Changeling;

public sealed class ChangelingSelectionTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [TestCase("Changeling")]
    [TestCase("BlueshiftChangeling")]
    [TestCase("CalmLing")]
    public async Task AdminSelectionGrantsOneRoleAndOpensEvolutionTree(string rule)
    {
        await Server.WaitAssertion(() =>
        {
            var minds = Server.System<SharedMindSystem>();
            var mind = minds.CreateMind(ServerSession.UserId, ServerSession.Name);
            minds.TransferTo(mind.Owner, SPlayer);
            var roles = Server.System<SharedRoleSystem>();
            roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");

            Server.System<AntagSelectionSystem>().ForceMakeAntag<ChangelingRuleComponent>(ServerSession, rule);
            Assert.That(roles.MindGetAllRoleInfo(mind.Owner).Where(r => r.Antagonist).Select(r => r.Prototype),
                Is.EqualTo(new[] { "Changeling" }));
        });

        await OpenEvolutionTree();
    }

    [Test]
    public async Task DebugImplantOpensEvolutionTree()
    {
        await Server.WaitPost(() =>
            Server.System<SharedSubdermalImplantSystem>().AddImplant(SPlayer, "AntagImplantChangeling"));
        await OpenEvolutionTree();
    }

    private async Task OpenEvolutionTree()
    {
        await Server.WaitAssertion(() =>
        {
            var store = SEntMan.GetComponent<StoreComponent>(SPlayer);
            Assert.That(store.Tree?.Id, Is.EqualTo("ChangelingEvolution"));
            Assert.That(store.Balance["EvolutionPoint"], Is.EqualTo(FixedPoint2.New(12)));
            var actions = Server.System<SharedActionsSystem>();
            var menu = actions.GetActions(SPlayer).Single(a =>
                SEntMan.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "ActionEvolutionMenu");
            actions.PerformAction(SPlayer, menu);
        });
        await RunTicks(10);
        await Client.WaitAssertion(() =>
        {
            var tree = GetWindow<StoreTreeMenu>().FindControl<NodeTreeView>("Tree");
            Assert.That(tree.Children.OfType<NodeTreeButton>().Any(n => n.State == NodeTreeState.Available), Is.True);
        });
    }
}
