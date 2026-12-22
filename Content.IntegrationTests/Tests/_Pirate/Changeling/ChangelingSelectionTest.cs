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
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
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
            var mind = CreatePassengerMind();
            Server.System<AntagSelectionSystem>().ForceMakeAntag<ChangelingRuleComponent>(ServerSession, rule);
            var roles = Server.System<SharedRoleSystem>().MindGetAllRoleInfo(mind);
            Assert.That(roles.Where(r => r.Antagonist).Select(r => r.Prototype),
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

    [TestCase(false)]
    [TestCase(true)]
    public async Task RemovingImplantPreservesRoleAndEvolutionBalance(bool implantFirst)
    {
        await Server.WaitAssertion(() =>
        {
            var mind = CreatePassengerMind();
            var implants = Server.System<SharedSubdermalImplantSystem>();
            void GrantRole() => Server.System<AntagSelectionSystem>()
                .ForceMakeAntag<ChangelingRuleComponent>(ServerSession, "Changeling");
            void SpendPoints() => SEntMan.GetComponent<StoreComponent>(SPlayer).Balance["EvolutionPoint"] = 7;

            if (!implantFirst)
            {
                GrantRole();
                SpendPoints();
            }

            var implant = implants.AddImplant(SPlayer, "AntagImplantChangeling")!.Value;
            if (implantFirst)
            {
                SpendPoints();
                GrantRole();
            }

            var component = SEntMan.GetComponent<SubdermalImplantComponent>(implant);
            Assert.That(component.ImplantedEntity, Is.EqualTo(SPlayer));
            implants.ForceRemove(SPlayer, implant);
            Assert.That(component.ImplantedEntity, Is.Null);
            Assert.That(Server.System<SharedRoleSystem>().MindHasRole<ChangelingRoleComponent>(mind), Is.True);
        });
        await RunTicks(1);
        await OpenEvolutionTree(7);
    }

    private EntityUid CreatePassengerMind()
    {
        var minds = Server.System<SharedMindSystem>();
        var mind = minds.CreateMind(ServerSession.UserId, ServerSession.Name);
        minds.TransferTo(mind.Owner, SPlayer);
        Server.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");
        return mind.Owner;
    }

    private async Task OpenEvolutionTree(int expectedBalance = 12)
    {
        await Server.WaitAssertion(() =>
        {
            var store = SEntMan.GetComponent<StoreComponent>(SPlayer);
            Assert.That(store.Tree?.Id, Is.EqualTo("ChangelingEvolution"));
            Assert.That(store.Balance["EvolutionPoint"], Is.EqualTo(FixedPoint2.New(expectedBalance)));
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
