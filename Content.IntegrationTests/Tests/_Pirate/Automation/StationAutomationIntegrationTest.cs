// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Linq;
using Content.Pirate.Shared.Circuits;
using Content.Server._Pirate.Circuits;
using Content.Server.Lathe;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Xenoarchaeology;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.DeviceNetwork;
using Content.Shared.Materials;
using Content.Shared.Research.Prototypes;
using Content.Shared.TextScreen;
using Content.Shared.Xenoarchaeology.Artifact;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Content.Shared.Xenoarchaeology.Equipment.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization.Manager;
using Robust.Shared.Serialization.Markdown;
using YamlDotNet.RepresentationModel;

namespace Content.IntegrationTests.Tests._Pirate.Automation;

[TestFixture]
public sealed class StationAutomationIntegrationTest
{
    [Test]
    public async Task DepartmentTechFabsShareCircuitsButOnlySciencePrintsImprinterBoard()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var lathe = server.System<LatheSystem>();
        var storage = server.System<SharedMaterialStorageSystem>();
        const string imprinterBoard = "CircuitImprinterMachineCircuitboard";
        string[] techFabs =
        [
            "EngineeringTechFab", "CargoTechFab", "ScienceTechFab",
            "ServiceTechFab", "SecurityTechFab", "MedicalTechFab",
        ];

        await server.WaitAssertion(() =>
        {
            foreach (var id in techFabs)
            {
                var fab = server.EntMan.SpawnAttachedTo(id, map.GridCoords);
                QueueRecipe("Circuit");
                QueueRecipe("CircuitEditorConsoleCircuitboard");
                QueueRecipe("CircuitHousing");
                QueueRecipe("CircuitHousingPortable");
                if (id == "ScienceTechFab")
                    QueueRecipe(imprinterBoard);
                else
                {
                    Assert.That(lathe.TryGetAvailableRecipes(fab, out var recipes, getUnavailable: true), Is.True, id);
                    Assert.That(recipes!.Any(recipe => recipe.Id == imprinterBoard), Is.False, id);
                }

                server.EntMan.DeleteEntity(fab);

                void QueueRecipe(string recipeId)
                {
                    var recipe = server.ProtoMan.Index<LatheRecipePrototype>(recipeId);
                    foreach (var (material, amount) in recipe.Materials)
                        Assert.That(storage.TryChangeMaterialAmount(fab, material, amount), Is.True, id);

                    Assert.That(lathe.TryAddToQueue(fab, recipe, 1), Is.True, $"{id}: {recipeId}");
                }
            }

            foreach (var id in new[] { "Autolathe", "CircuitImprinter" })
            {
                var machine = server.EntMan.SpawnAttachedTo(id, map.GridCoords);
                var isAutolathe = id == "Autolathe";
                Assert.That(lathe.TryGetAvailableRecipes(machine, out var recipes, getUnavailable: !isAutolathe), Is.True, id);
                Assert.That(recipes!.Any(r => r.Id == "CircuitHousing"), Is.EqualTo(isAutolathe), id);
                Assert.That(recipes!.Any(r => r.Id == "CircuitHousingPortable"), Is.EqualTo(isAutolathe), id);
                server.EntMan.DeleteEntity(machine);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EditorRejectsEditsForRemovedGatesAndReplacedBoards()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        await server.WaitAssertion(() =>
        {
            var console = entities.SpawnAttachedTo("ComputerCircuitEditor", map.GridCoords);
            var editor = entities.GetComponent<CircuitEditorComponent>(console);
            var board = entities.SpawnAttachedTo("Circuit", map.GridCoords);
            var data = entities.GetComponent<CircuitComponent>(board).Data;
            var last = new CircuitConstantGate();
            data.Gates.AddRange([new CircuitConstantGate(), new CircuitConstantGate(), last]);
            Assert.That(slots.TryInsert(console, "circuit", board, null), Is.True);

            // Two clients confirm different removals against the same three-gate layout.
            var revision = editor.Revision;
            void Remove(int index) => entities.EventBus.RaiseLocalEvent(console,
                new CircuitEditorRemoveGateMessage(index) { UiKey = CircuitEditorUiKey.Key, Revision = revision });
            Remove(0);
            Remove(1);
            Assert.That(data.Gates, Has.Count.EqualTo(2));
            Assert.That(data.Gates[1], Is.SameAs(last));

            revision = editor.Revision;
            Assert.That(slots.TryEject(console, "circuit", null, out _), Is.True);
            var replacement = entities.SpawnAttachedTo("Circuit", map.GridCoords);
            var replacementData = entities.GetComponent<CircuitComponent>(replacement).Data;
            replacementData.Gates.Add(new CircuitConstantGate());
            Assert.That(slots.TryInsert(console, "circuit", replacement, null), Is.True);
            Remove(0);
            Assert.That(replacementData.Gates, Has.Count.EqualTo(1));

            revision = editor.Revision;
            Remove(0);
            Assert.That(replacementData.Gates, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SavedCircuitRunsInBatteryHousingAndStopsWhenCellIsRemoved()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        EntityUid board = default, housing = default;

        await server.WaitAssertion(() =>
        {
            var program = new CircuitData
            {
                Gates =
                [
                    new CircuitIfElse { Inputs = [CircuitIndex.Port(0), CircuitIndex.Gate(1), CircuitIndex.Gate(2)] },
                    new CircuitConstantGate { Value = CircuitValue.From("Зайнято") },
                    new CircuitConstantGate { Value = CircuitValue.From("Вільно") },
                ],
            };
            program.OutputIndices[0] = CircuitIndex.Gate(0);
            var serializer = server.ResolveDependency<ISerializationManager>();
            using var writer = new StringWriter();
            serializer.WriteValue(program, notNullableOverride: true).Write(writer);
            var yaml = new YamlStream();
            yaml.Load(new StringReader(writer.ToString()));
            var data = serializer.Read<CircuitData>(yaml.Documents[0].RootNode.ToDataNode(), notNullableOverride: true);
            Assert.That(data.Validate(), Is.True);

            board = entities.SpawnAttachedTo("Circuit", map.GridCoords);
            housing = entities.SpawnAttachedTo("CircuitHousingPortable", map.GridCoords);
            var cell = entities.SpawnAttachedTo("PowerCellMedium", map.GridCoords);
            entities.GetComponent<CircuitComponent>(board).Data = data;
            Assert.That(slots.TryInsert(housing, "circuit", board, null), Is.True);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell, null), Is.True);
            Assert.That(data.Gates[0].Output.Text, Is.EqualTo("Вільно"));
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var circuit = entities.GetComponent<CircuitComponent>(board);
            Assert.That(circuit.GetValue(circuit.Data.OutputIndices[0]).Text, Is.EqualTo("Вільно"));
            var input = new SignalReceivedEvent("Circuit1", Data: new NetworkPayload
            {
                [DeviceNetworkConstants.LogicState] = SignalState.High,
            });
            entities.EventBus.RaiseLocalEvent(housing, ref input);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var circuit = entities.GetComponent<CircuitComponent>(board);
            Assert.That(circuit.GetValue(circuit.Data.OutputIndices[0]).Text, Is.EqualTo("Зайнято"));
            Assert.That(slots.TryEject(housing, "cell_slot", null, out var cell), Is.True);
            Assert.That(entities.GetComponent<CircuitHousingComponent>(housing).Powered, Is.False);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell!.Value, null), Is.True);
            Assert.That(circuit.GetValue(circuit.Data.OutputIndices[0]).Text, Is.EqualTo("Вільно"));
            entities.DeleteEntity(housing);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LinkingAnotherSinkOnlyInitializesTheNewLink()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var links = server.System<SharedDeviceLinkSystem>();

        await server.WaitAssertion(() =>
        {
            var housing = entities.SpawnAttachedTo("CircuitHousingPortable", map.GridCoords);
            var board = entities.SpawnAttachedTo("Circuit", map.GridCoords);
            var cell = entities.SpawnAttachedTo("PowerCellMedium", map.GridCoords);
            var program = entities.GetComponent<CircuitComponent>(board).Data;
            program.Gates.Add(new CircuitConstantGate { Value = CircuitValue.From(true) });
            program.OutputIndices[0] = CircuitIndex.Gate(0);
            Assert.That(slots.TryInsert(housing, "circuit", board, null), Is.True);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell, null), Is.True);

            var first = entities.SpawnAttachedTo("SignalScreen", map.GridCoords);
            var second = entities.SpawnAttachedTo("SignalScreen", map.GridCoords);
            Assert.That(links.ToggleLink(null, housing, first, "Circuit1", "Text"), Is.True);
            Assert.That(links.ToggleLink(null, housing, second, "Circuit1", "Text"), Is.True);
            // The counters decay each tick, so check both before advancing the simulation.
            Assert.That(links.GetEffectiveInvokeCounter(entities.GetComponent<DeviceLinkSinkComponent>(first)), Is.EqualTo(1));
            Assert.That(links.GetEffectiveInvokeCounter(entities.GetComponent<DeviceLinkSinkComponent>(second)), Is.EqualTo(1));
            entities.DeleteEntity(housing);
            entities.DeleteEntity(first);
            entities.DeleteEntity(second);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HousingRestoresConnectedLevelsButNotPulsesAfterBatteryReplacement()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var links = server.System<SharedDeviceLinkSystem>();
        EntityUid housing = default, board = default, source = default;

        await server.WaitAssertion(() =>
        {
            housing = entities.SpawnAttachedTo("CircuitHousingPortable", map.GridCoords);
            board = entities.SpawnAttachedTo("Circuit", map.GridCoords);
            source = entities.SpawnAttachedTo("SignalSwitch", map.GridCoords);
            Assert.That(slots.TryInsert(housing, "circuit", board, null), Is.True);
            Assert.That(links.ToggleLink(null, source, housing, "Status", "Circuit1"), Is.True);
            Assert.That(links.ToggleLink(null, source, housing, "On", "Circuit2"), Is.True);
            links.SendSignal(source, "Status", true);
            links.InvokePort(source, "On");
        });
        await pair.RunTicksSync(4);
        await server.WaitAssertion(() =>
        {
            var cell = entities.SpawnAttachedTo("PowerCellMedium", map.GridCoords);
            var circuit = entities.GetComponent<CircuitComponent>(board);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell, null), Is.True);
            Assert.That(circuit.GetBool(CircuitIndex.Port(0)), Is.True);
            Assert.That(circuit.GetBool(CircuitIndex.Port(1)), Is.False);

            Assert.That(slots.TryEject(housing, "cell_slot", null, out _), Is.True);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell, null), Is.True);
            Assert.That(circuit.GetBool(CircuitIndex.Port(0)), Is.True);

            Assert.That(slots.TryEject(housing, "cell_slot", null, out _), Is.True);
            links.RemoveSinkFromSource(source, housing);
            Assert.That(slots.TryInsert(housing, "cell_slot", cell, null), Is.True);
            Assert.That(circuit.GetBool(CircuitIndex.Port(0)), Is.False);
            entities.DeleteEntity(housing);
            entities.DeleteEntity(source);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SignalScreenDisplaysLastValidSignalAfterCooldown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var appearance = server.System<SharedAppearanceSystem>();
        EntityUid screen = default;

        await server.WaitAssertion(() =>
        {
            screen = entities.SpawnAttachedTo("SignalScreen", map.GridCoords);
            void Send(NetworkPayload data)
            {
                var signal = new SignalReceivedEvent("Text", Data: data);
                entities.EventBus.RaiseLocalEvent(screen, ref signal);
            }

            Send(new NetworkPayload { [DeviceNetworkConstants.LogicState] = SignalState.Low });
            Send(new NetworkPayload { ["logic_int"] = 42 });
            Send(new NetworkPayload { ["logic_string"] = "Зайнято" });
            Send(new NetworkPayload { ["unsupported"] = true });
            Assert.That(appearance.TryGetData<string>(screen, TextScreenVisuals.ScreenText, out var text), Is.True);
            Assert.That(text, Is.EqualTo("false"));
        });
        await pair.RunSeconds(1);
        await server.WaitAssertion(() =>
        {
            Assert.That(appearance.TryGetData<string>(screen, TextScreenVisuals.ScreenText, out var text), Is.True);
            Assert.That(text, Is.EqualTo("Зайнято"));
            entities.DeleteEntity(screen);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScannerRecordsAttemptsWhileSharingAnAnalyzerWithItsConsole()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var links = server.System<SharedDeviceLinkSystem>();
        var scanners = server.System<AdvancedNodeScannerSystem>();
        EntityUid console = default, analyzer = default, scanner = default;

        await server.WaitAssertion(() =>
        {
            console = entities.SpawnAttachedTo("ComputerAnalysisConsole", map.GridCoords);
            analyzer = entities.SpawnAttachedTo("MachineArtifactAnalyzer", map.GridCoords);
            scanner = entities.SpawnAttachedTo("MachineAdvancedNodeScanner", map.GridCoords);
            var power = server.System<PowerReceiverSystem>();
            power.SetNeedsPower(console, false);
            power.SetNeedsPower(analyzer, false);
            power.SetNeedsPower(scanner, false);
            Assert.That(links.ToggleLink(null, console, analyzer, "ArtifactAnalyzerSender", "ArtifactAnalyzerReceiver"), Is.True);
            Assert.That(links.ToggleLink(null, scanner, analyzer,
                AdvancedNodeScannerComponent.SourcePort, AdvancedNodeScannerComponent.SinkPort), Is.True);
        });
        await pair.RunSeconds(1);
        await server.WaitAssertion(() =>
        {
            var consoleComp = entities.GetComponent<AnalysisConsoleComponent>(console);
            var analyzerComp = entities.GetComponent<ArtifactAnalyzerComponent>(analyzer);
            var scannerComp = entities.GetComponent<AdvancedNodeScannerComponent>(scanner);
            Assert.That(analyzerComp.Console, Is.EqualTo(console));
            Assert.That(scanners.ApplyBonus(consoleComp, 100), Is.EqualTo(105));

            var artifact = entities.SpawnAttachedTo("ComplexXenoArtifactItem", map.GridCoords);
            analyzerComp.CurrentArtifact = artifact;
            var comp = entities.GetComponent<XenoArtifactComponent>(artifact);
            var artifacts = server.System<SharedXenoArtifactSystem>();
            var node = artifacts.GetAllNodes((artifact, comp)).First();
            artifacts.TriggerXenoArtifact((artifact, comp), node, force: true);
            var attempt = entities.GetComponent<XenoArtifactUnlockingComponent>(artifact);
            artifacts.CancelUnlockingState((artifact, attempt, comp));

            var entry = scannerComp.History.Single();
            Assert.That(entry.TriggeredNodes, Is.EquivalentTo(new[] { artifacts.GetIndex((artifact, comp), node) }));
            Assert.That(entry.UnlockedNode, Is.Null);
            links.RemoveSinkFromSource(scanner, analyzer);
            Assert.That(scanners.ApplyBonus(consoleComp, 100), Is.EqualTo(100));
            Assert.That(analyzerComp.Console, Is.EqualTo(console));
            entities.DeleteEntity(artifact);
            entities.DeleteEntity(scanner);
            entities.DeleteEntity(analyzer);
            entities.DeleteEntity(console);
        });
        await pair.CleanReturnAsync();
    }
}
