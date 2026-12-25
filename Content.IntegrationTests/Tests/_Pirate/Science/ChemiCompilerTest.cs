// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Shared.ChemiCompiler;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Materials;
using Content.Shared.Power;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;

namespace Content.IntegrationTests.Tests._Pirate.Science;

public sealed class ChemiCompilerTest : InteractionTest
{
    private const ChemiCompilerUiKey Key = ChemiCompilerUiKey.Key;

    private async Task<(EntityUid Machine, EntityUid Source, EntityUid TargetBeaker)> SetupCompiler(int initialWater = 15)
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
            Assert.That(solutions.TryAddSolution(solution!.Value, new Solution("Water", initialWater)), Is.True);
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
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, program));
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 1, "[[+]-"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.GetComponent<ChemiCompilerComponent>(machine).Programs[0], Is.EqualTo(program));
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(10f));
            Assert.That(solutions.GetTotalPrototypeQuantity(target, "Water").Float(), Is.EqualTo(5f));
        });

        // Empty r3, vial without glass, patch without cloth. None should consume reagent.
        await SendBui(Key, new ChemiCompilerSaveMessage(5, 0, "+}++)++'@+++++++)@++)@"));
        await SendBui(Key, new ChemiCompilerRunMessage(5, 1));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(10f));
        });
    }

    [Test]
    public async Task RepeatedIsolationKeepsTheSelectedReagent()
    {
        var (_, source, target) = await SetupCompiler();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(solutions.TryGetFitsInDispenser(source, out var solution, out _), Is.True);
            Assert.That(solutions.TryAddSolution(solution!.Value, new Solution("Sugar", 10)), Is.True);
        });

        // From reservoir 1 to 2, take 2 units of the second reagent twice.
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "+}+)'##"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(2);
        await Server.WaitAssertion(() =>
        {
            Assert.That(solutions.GetTotalPrototypeQuantity(target, "Sugar").Float(), Is.EqualTo(4f));
            Assert.That(solutions.GetTotalPrototypeQuantity(target, "Water").Float(), Is.Zero);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Sugar").Float(), Is.EqualTo(6f));
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(15f));
        });
    }

    [Test]
    public async Task VialOverflowKeepsTheFirstReagentAtItsIndex()
    {
        var (machine, source, _) = await SetupCompiler(45);
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var storage = Server.System<SharedMaterialStorageSystem>();
        await Server.WaitAssertion(() =>
        {
            Assert.That(storage.TryChangeMaterialAmount(machine, "Glass", 200), Is.True);
            Assert.That(solutions.TryGetFitsInDispenser(source, out var solution, out _), Is.True);
            Assert.That(solutions.TryAddSolution(solution!.Value, new Solution("Sugar", 10)), Is.True);
        });

        // Request 45 units from index 1 twice. A vial holds only 30, so the second must get the remaining 15.
        var program = "+}+++++++++++)>" + new string('+', 45) + "'<-----------##";
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, program));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(4);
        await Server.WaitAssertion(() =>
        {
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.Zero);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Sugar").Float(), Is.EqualTo(10f));
            Assert.That(storage.GetMaterialAmount(machine, "Glass"), Is.Zero);
        });
    }

    [Test]
    public async Task PrintsVialPatchAndPillsWithOverflowReturnedToSource()
    {
        var (machine, source, _) = await SetupCompiler(80);
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var storage = Server.System<SharedMaterialStorageSystem>();
        string[] materials = ["Glass", "Plastic", "Cloth"];
        await Server.WaitAssertion(() =>
        {
            foreach (var material in materials)
                Assert.That(storage.TryChangeMaterialAmount(machine, material, 150), Is.True);
        });

        // Each transfer requests 35 u. The vial takes 30, the basic patch 20,
        // leaving 30 for two pills. Discarding overflow would leave only 10.
        var program = "+}+++++++++++)>" + new string('+', 35) + "'@<++)@---)@";
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, program));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(5);
        var outputs = await DoEntityLookup();
        await Server.WaitAssertion(() =>
        {
            float[] Doses(string prototype) => outputs
                .Where(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == prototype)
                .Select(uid => solutions.GetTotalPrototypeQuantity(uid, "Water").Float())
                .ToArray();

            Assert.That(Doses("ChemistryEmptyVial"), Is.EquivalentTo(new[] { 30f }));
            Assert.That(Doses("MedicalPatchBasic"), Is.EquivalentTo(new[] { 20f }));
            Assert.That(Doses("Pill"), Is.EquivalentTo(new[] { 20f, 10f }));
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.Zero);
            foreach (var material in materials)
                Assert.That(storage.GetMaterialAmount(machine, material), Is.EqualTo(50));
        });
    }

    [Test]
    public async Task VialHyposprayUsesM7OutputAndChangesSourceWhenSwapped()
    {
        var (machine, _, _) = await SetupCompiler();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var slots = Server.System<ItemSlotsSystem>();
        await Server.WaitAssertion(() =>
            Assert.That(Server.System<SharedMaterialStorageSystem>().TryChangeMaterialAmount(machine, "Glass", 100), Is.True));

        // Reservoir one to target twelve, dose twelve.
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "+}+++++++++++)'@"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(3);
        var outputs = await DoEntityLookup();

        EntityUid printed = default;
        EntityUid injector = default;
        EntityUid patient = default;
        void Inject() => SEntMan.EventBus.RaiseLocalEvent(injector,
            new AfterInteractEvent(SPlayer, injector, patient, SEntMan.GetCoordinates(PlayerCoords), true));

        await Server.WaitAssertion(() =>
        {
            // The one-handed InteractionTestMob can hold an injector but has no bloodstream.
            patient = SEntMan.SpawnAtPosition("MobHuman", SEntMan.GetCoordinates(PlayerCoords));
            printed = outputs.Single(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "ChemistryEmptyVial");
            Assert.That(solutions.GetTotalPrototypeQuantity(printed, "Water").Float(), Is.EqualTo(12f));
            injector = SEntMan.SpawnAtPosition("MedicalHyposprayEmpty", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(Server.System<SharedHandsSystem>().TryPickupAnyHand(SPlayer, injector), Is.True);
            Assert.That(slots.TryInsert(injector, "vial", printed, null), Is.True);
            var before = solutions.GetTotalPrototypeQuantity(patient, "Water");
            Inject();
            Assert.That((solutions.GetTotalPrototypeQuantity(patient, "Water") - before).Float(), Is.EqualTo(5f));
            Assert.That(solutions.GetTotalPrototypeQuantity(printed, "Water").Float(), Is.EqualTo(7f));
            Assert.That(slots.TryEject(injector, "vial", null, out var old), Is.True);
            Assert.That(old, Is.EqualTo(printed));
        });

        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            Inject(); // no residual dose in the empty body
            var beaker = SEntMan.SpawnAtPosition("LargeBeaker", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(slots.TryInsert(injector, "vial", beaker, null), Is.False);
            var fresh = SEntMan.SpawnAtPosition("ChemistryEmptyVial", SEntMan.GetCoordinates(PlayerCoords));
            Assert.That(solutions.TryGetFitsInDispenser(fresh, out var solution, out _), Is.True);
            Assert.That(solutions.TryAddSolution(solution!.Value, new Solution("Water", 3)), Is.True);
            Assert.That(slots.TryInsert(injector, "vial", fresh, null), Is.True);
            Inject();
            Assert.That(solutions.GetTotalPrototypeQuantity(fresh, "Water").Float(), Is.Zero);
            Assert.That(solutions.GetTotalPrototypeQuantity(printed, "Water").Float(), Is.EqualTo(7f));
        });
    }

    [Test]
    public async Task IncompatibleOutputsRefundWaterAndDoNotConsumeMaterials()
    {
        var (machine, source, _) = await SetupCompiler();
        var solutions = Server.System<SharedSolutionContainerSystem>();
        var storage = Server.System<SharedMaterialStorageSystem>();
        string[] materials = ["Glass", "Plastic", "Cloth"];
        await Server.WaitAssertion(() =>
        {
            foreach (var material in materials)
                Assert.That(storage.TryChangeMaterialAmount(machine, material, 100), Is.True);

            var comp = SEntMan.GetComponent<ChemiCompilerComponent>(machine);
            comp.VialPrototype = "Wrench";
            comp.PatchPrototypes = ["Wrench"];
        });

        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "+}+++++++++++)'@++)@"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(3);
        var outputs = await DoEntityLookup();
        await Server.WaitAssertion(() =>
        {
            Assert.That(outputs.Any(uid => SEntMan.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "Wrench"), Is.False);
            Assert.That(solutions.GetTotalPrototypeQuantity(source, "Water").Float(), Is.EqualTo(15f));
            foreach (var material in materials)
                Assert.That(storage.GetMaterialAmount(machine, material), Is.EqualTo(100));
        });
    }

    [Test]
    public async Task StaleMessagesCannotRunOrOverwriteAnotherOperatorsProgram()
    {
        var (machine, _, _) = await SetupCompiler();
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "+[]"));
        // A second user clicked before receiving the first user's save.
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "-"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 0));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.False);
            Assert.That(SEntMan.GetComponent<ChemiCompilerComponent>(machine).Programs[0], Is.EqualTo("+[]"));
        });

        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 1, "-"));
        await Server.WaitAssertion(() =>
        {
            Assert.That(SEntMan.HasComponent<ActiveChemiCompilerComponent>(machine), Is.True);
            Assert.That(SEntMan.GetComponent<ChemiCompilerComponent>(machine).Programs[0], Is.EqualTo("+[]"));
        });
        await SendBui(Key, new ChemiCompilerHaltMessage());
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
        await SendBui(Key, new ChemiCompilerSaveMessage(0, 0, "+[]"));
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await RunSeconds(1);
        await Server.WaitAssertion(() =>
        {
            AssertLocked(false);
            comp.MaxInstructions = 100000;
        });
        await SendBui(Key, new ChemiCompilerRunMessage(0, 1));
        await Server.WaitAssertion(() =>
        {
            AssertLocked(true);
            var outage = new PowerChangedEvent(false, 0);
            SEntMan.EventBus.RaiseLocalEvent(machine, ref outage);
            AssertLocked(false);
        });
    }
}
