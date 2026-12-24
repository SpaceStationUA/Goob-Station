// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Shared.Chemistry.EntitySystems;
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
        AssertPrototype("GrenadeShrapnelRev");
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
