// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.Plumbing.UI;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Plumbing;
using Content.Shared._Pirate.Plumbing;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.FixedPoint;

namespace Content.IntegrationTests.Tests._Pirate.Science;

public sealed class PlumbingSmartDispenserTest : InteractionTest
{
    [Test]
    public async Task DispensesOnlyTheSelectedBloodSample()
    {
        var dispenser = ToServer(await SpawnTarget("PlumbingSmartDispenser"));
        var beaker = ToServer(await PlaceInHands("LargeBeaker"));
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var first = new ReagentId("Blood", [new DnaData { DNA = "first" }]);
        var second = new ReagentId("Blood", [new DnaData { DNA = "second" }]);

        await Server.WaitAssertion(() =>
        {
            ToggleNeedPower();
            Assert.That(solutions.TryGetSolution(dispenser, "fridge", out var source, out _), Is.True);
            Assert.That(solutions.TryAddReagent(source!.Value, first, FixedPoint2.New(195), out _), Is.True);
            Assert.That(solutions.TryAddReagent(source.Value, second, FixedPoint2.New(10), out _), Is.True);

            var pull = new PlumbingPullIntoAttemptEvent(beaker, first, FixedPoint2.New(10));
            SEntMan.EventBus.RaiseLocalEvent(dispenser, ref pull);
            Assert.That(pull.Cancelled, Is.False);
            Assert.That(pull.MaxAllowed, Is.EqualTo(FixedPoint2.New(5)));
        });

        await RunTicks(5);
        await Interact();
        await RunTicks(15);
        var window = GetWindow<PlumbingSmartDispenserWindow>();
        var row = GetControlFromChildren<ClickableBeakerBarChart>(chart => chart.ReagentId == second, window);
        Assert.That(row.Disabled, Is.False);
        await ClickControl(row);
        await RunTicks(15);

        await Server.WaitAssertion(() =>
        {
            Assert.That(solutions.TryGetFitsInDispenser(beaker, out _, out var received), Is.True);
            Assert.That(received!.GetReagentQuantity(second), Is.EqualTo(FixedPoint2.New(10)));
        });

        // A stale request for the depleted sample must never fall back to the other donor.
        await SendBui(PlumbingSmartDispenserUiKey.Key, new PlumbingSmartDispenserDispenseReagentMessage(second));
        await Server.WaitAssertion(() =>
        {
            Assert.That(solutions.TryGetSolution(dispenser, "fridge", out _, out var stored), Is.True);
            Assert.That(stored!.GetReagentQuantity(first), Is.EqualTo(FixedPoint2.New(195)));
            Assert.That(stored.GetReagentQuantity(second), Is.EqualTo(FixedPoint2.Zero));
            Assert.That(solutions.GetTotalPrototypeQuantity(beaker, "Blood"), Is.EqualTo(FixedPoint2.New(10)));
        });
    }
}
