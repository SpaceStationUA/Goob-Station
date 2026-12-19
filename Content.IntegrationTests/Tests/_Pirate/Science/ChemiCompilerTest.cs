// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Shared.ChemiCompiler;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Power;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;

namespace Content.IntegrationTests.Tests._Pirate.Science;

public sealed class ChemiCompilerTest : InteractionTest
{
    private const ChemiCompilerUiKey Key = ChemiCompilerUiKey.Key;

    private async Task<(EntityUid Machine, EntityUid Source, EntityUid TargetBeaker)> SetupCompiler()
    {
        var machine = ToServer(await SpawnTarget("ChemiCompiler"));
        var slots = Server.System<ItemSlotsSystem>();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        EntityUid source = default;
        EntityUid target = default;
        await Server.WaitAssertion(() =>
        {
            ToggleNeedPower();
            source = SEntMan.SpawnAtPosition("LargeBeaker", SEntMan.GetCoordinates(PlayerCoords));
            target = SEntMan.SpawnAtPosition("LargeBeaker", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(slots.TryInsert(machine, "reservoir1", source, null), Is.True);
            Assert.That(slots.TryInsert(machine, "reservoir2", target, null), Is.True);
            Assert.That(solutions.TryGetFitsInDispenser(source, out var solution, out _), Is.True);
            Assert.That(solutions.TryAddSolution(solution!.Value, new Solution("Water", 15)), Is.True);
        });
        await RunTicks(15);
        await PressKey(EngineKeyFunctions.Use);
        await RunTicks(15);
        return (machine, source, target);
    }

    [Test]
    public async Task GuideProgramTransfersWaterAndRefundsFailedOutputs()
    {
        var (machine, source, target) = await SetupCompiler();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        const string program = "+}+)+++'@";
        await SendBui(Key, new ChemiCompilerSaveMessage(0, program));
        await SendBui(Key, new ChemiCompilerSaveMessage(0, "[[+]-"));
        await SendBui(Key, new ChemiCompilerRunMessage(0));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ChemiCompilerComponent>(machine).Programs[0], Is.EqualTo(program));
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(10f));
            Assert.That(solutions.GetTotalPrototypeQuantity(target, "Water").Float(), Is.EqualTo(5f));
        });

        // Empty r3, vial without glass, patch without cloth. None should consume reagent.
        await SendBui(Key, new ChemiCompilerSaveMessage(5, "+}++)++'@+++++++)@++)@"));
        await SendBui(Key, new ChemiCompilerRunMessage(5));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(10f));
        });
    }

    [Test]
    public async Task InstructionLimitAndPowerLossReleaseAllReservoirs()
    {
        var (machine, _, _) = await SetupCompiler();
        var slots = Server.System<ItemSlotsSystem>();
        var comp = SEntMan.GetComponent<ChemiCompilerComponent>(machine);

        void AssertLocked(bool locked)
        {
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.EqualTo(locked));
            for (var i = 1; i <= ChemiCompilerComponent.Reservoirs; i++)
            {
                Assert.That(slots.TryGetSlot(machine, comp.SlotId(i), out var slot), Is.True);
                Assert.That(slot!.Locked, Is.EqualTo(locked));
            }
        }

        await Server.WaitPost(() => comp.MaxInstructions = 10);
        await SendBui(Key, new ChemiCompilerSaveMessage(0, "+[]"));
        await SendBui(Key, new ChemiCompilerRunMessage(0));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertLocked(false);
            comp.MaxInstructions = 100000;
        });
        await SendBui(Key, new ChemiCompilerRunMessage(0));
        await Server.WaitAssertion(() =>
        {
            AssertLocked(true);
            var outage = new PowerChangedEvent(false, 0);
            SEntMan.EventBus.RaiseLocalEvent(machine, ref outage);
            AssertLocked(false);
        });
    }
}
