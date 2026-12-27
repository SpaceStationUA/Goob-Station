// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server.Cargo.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Contraband;
using Content.Shared.DoAfter;
using Content.Shared.FixedPoint;
using Content.Shared.Stacks;

namespace Content.IntegrationTests.Tests._Pirate.Tools;

public sealed class ImprovisedFragCraftingTest : InteractionTest
{
    [TestCase("DrinkColaCan", 0)]
    [TestCase("DrinkColaCanEmpty", 1)]
    public async Task CannotStartWithFilledCan(string prototype, int addedFuel)
    {
        await SpawnTarget(prototype, PlayerCoords);
        if (addedFuel > 0)
            await AddFuel(addedFuel);
        var igniter = await SpawnEntity("Igniter", SEntMan.GetCoordinates(PlayerCoords));

        await CraftItem("ImprovisedFragBomb", shouldSucceed: false);

        AssertExists();
        Assert.That(SEntMan.EntityExists(igniter));
    }

    [Test]
    public async Task CraftImprovisedFragBomb()
    {
        await CraftEmptyStage();

        await InteractUsing("MetalShrapnel1", 5);
        AssertPrototype("FragBombShrapnel");

        await AddFuel(30);
        await InteractUsing(Screw);
        AssertPrototype("FragBombFuel");

        await InteractUsing(Cable, 5);
        AssertPrototype("GrenadeShrapnelImprovised");
        await Server.WaitPost(() =>
        {
            var result = SEntMan.GetEntity(Target!.Value);
            Assert.That(SEntMan.GetComponent<ContrabandComponent>(result).Severity.Id, Is.EqualTo("Major"));
            Assert.That(SEntMan.System<PricingSystem>().GetPrice(result), Is.Zero);
        });
    }

    [Test]
    public async Task FilledEmptyStageCannotBeTakenApart()
    {
        await CraftEmptyStage();
        await AddFuel(10);

        await InteractUsing(Pry);
        AssertPrototype("FragBombEmpty");
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task InterruptedInsertionKeepsMaterialsAndAllowsDisassembly(bool refill)
    {
        await CraftEmptyStage();
        var stack = await PlaceInHands("MetalShrapnel1", 5);
        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters, Is.Not.Empty);

        if (refill)
        {
            await AddFuel(1);
            await AwaitDoAfters();
            await Server.WaitPost(() =>
            {
                var solutions = SEntMan.System<SharedSolutionContainerSystem>();
                Assert.That(solutions.TryGetSolution(SEntMan.GetEntity(Target!.Value), "drink", out var solution, out _));
                Assert.That(solutions.RemoveReagent(solution!.Value, "WeldingFuel", 1), Is.EqualTo(FixedPoint2.New(1)));
            });
        }
        else
        {
            await CancelDoAfters();
        }

        AssertPrototype("FragBombEmpty");
        Assert.That(SEntMan.GetComponent<StackComponent>(ToServer(stack)).Count, Is.EqualTo(5));
        await Drop();
        await InteractUsing(Pry);
        await FindEntity("DrinkColaCanEmpty");
        await FindEntity("Igniter");
    }

    [TestCase("FragBombShrapnel", false)]
    [TestCase("FragBombEmpty", false)]
    [TestCase("FragBombEmpty", true)]
    public async Task SimultaneousPryingOnlyDismantlesOneStage(string stage, bool cancelOther)
    {
        await SpawnTarget(stage);
        await PlaceInHands(Pry);
        var other = ToServer(await Spawn("InteractionTestMob", PlayerCoords));
        var crowbar = ToServer(await Spawn(Pry, PlayerCoords));
        await Server.WaitPost(() =>
        {
            Assert.That(HandSys.TryPickup(other, crowbar));
            var coords = SEntMan.GetCoordinates(TargetCoords);
            InteractSys.UserInteraction(SPlayer, coords, STarget);
            InteractSys.UserInteraction(other, coords, STarget);
        });

        await RunTicks(5);
        Assert.That(ActiveDoAfters, Is.Not.Empty);
        var otherActions = SEntMan.GetComponent<DoAfterComponent>(other).DoAfters;
        Assert.That(otherActions, Has.Count.EqualTo(1));
        if (cancelOther)
            await Server.WaitPost(() => DoAfterSys.Cancel(other, otherActions.Keys.Single()));
        await AwaitDoAfters();

        if (stage == "FragBombEmpty")
        {
            await FindEntity("DrinkColaCanEmpty");
            await FindEntity("Igniter");
            return;
        }

        await FindEntity("FragBombEmpty");
        await FindEntity(("MetalShrapnel", 5));
    }

    [Test]
    public async Task DryEmptyStageCanBeTakenApart()
    {
        await CraftEmptyStage();

        await InteractUsing(Pry);
        await FindEntity("DrinkColaCanEmpty");
        await FindEntity("Igniter");
    }

    private async Task CraftEmptyStage()
    {
        await SpawnEntity("DrinkColaCanEmpty", SEntMan.GetCoordinates(PlayerCoords));
        await SpawnEntity("Igniter", SEntMan.GetCoordinates(PlayerCoords));
        await CraftItem("ImprovisedFragBomb");
        await Drop(); // the next step puts another item in the same hand
        Target = SEntMan.GetNetEntity(await FindEntity("FragBombEmpty"));
    }

    private async Task AddFuel(int amount)
    {
        await Server.WaitPost(() =>
        {
            var solutions = SEntMan.System<SharedSolutionContainerSystem>();
            Assert.That(solutions.TryGetSolution(SEntMan.GetEntity(Target!.Value), "drink", out var solution, out _));
            Assert.That(solutions.TryAddReagent(solution!.Value, "WeldingFuel", FixedPoint2.New(amount)));
        });
        await RunTicks(5);
    }
}
