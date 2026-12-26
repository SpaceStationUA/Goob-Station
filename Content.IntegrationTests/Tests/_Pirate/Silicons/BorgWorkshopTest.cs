// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.IntegrationTests.Tests.Interaction;
using Content.Pirate.Server.Silicons.Borgs;
using Content.Server.Silicons.Borgs;
using Content.Server.Silicons.Laws;
using Content.Shared._CorvaxNext.Silicons.Borgs.Components;
using Content.Shared._Pirate.Silicons;
using Content.Shared._Pirate.Silicons.LawProgrammer;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Lock;
using Content.Shared.Mind;
using Content.Shared.Radio.Components;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Silicons.Laws;
using Content.Shared.Storage.EntitySystems;
using Content.Shared.Wires;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Silicons;

public sealed class BorgWorkshopTest : InteractionTest
{
    private void OpenPanel(EntityUid borg)
    {
        Server.System<LockSystem>().Unlock(borg, null);
        var panel = SEntMan.GetComponent<WiresPanelComponent>(borg);
        Assert.That(Server.System<SharedWiresSystem>().TogglePanel(borg, panel, true), Is.True);
    }

    private async Task<EntityUid> LoadProgrammer(string board)
    {
        var tool = ToServer(await PlaceInHands("LawProgrammer"));
        await Server.WaitAssertion(() =>
        {
            var slots = Server.System<ItemSlotsSystem>();
            var item = SEntMan.SpawnAttachedTo(board, MapData.GridCoords);
            Assert.That(slots.TryInsert(tool, "law_board_slot", item, null), Is.True);
        });
        return tool;
    }

    [Test]
    public async Task ResetRetainsOccupantAndLawsButReplacesHardware()
    {
        var borg = ToServer(await SpawnTarget("BorgChassisSecurityPowered"));
        var chassis = SEntMan.GetComponent<BorgChassisComponent>(borg);
        var type = SEntMan.GetComponent<BorgSwitchableTypeComponent>(borg);
        var minds = Server.System<SharedMindSystem>();
        var slots = Server.System<ItemSlotsSystem>();
        var containers = Server.System<SharedContainerSystem>();
        var laws = Server.System<SiliconLawSystem>();
        var brain = ToServer(await Spawn("PositronicBrain"));
        var extra = ToServer(await Spawn("BorgModuleFireExtinguisher"));
        EntityUid occupant = default;
        var cell = slots.GetItemOrNull(borg, "cell_slot");
        await Server.WaitAssertion(() =>
        {
            OpenPanel(borg);
            Assert.That(containers.Insert(brain, chassis.BrainContainer), Is.True);
            occupant = minds.CreateMind(null).Owner;
            minds.TransferTo(occupant, borg);
            Server.System<BorgSystem>().InsertModule((borg, chassis), extra);
            Server.System<SharedUserInterfaceSystem>().OpenUi(borg, BorgUiKey.Key, SPlayer);
        });
        await RunTicks(10);
        await SendBui(BorgUiKey.Key, new BorgResetChassisBuiMessage());
        Assert.That(ActiveDoAfters, Is.Empty);
        Assert.That(chassis.ModuleContainer.ContainedEntities, Does.Contain(extra));
        await Server.WaitAssertion(() => Assert.That(containers.Remove(extra, chassis.ModuleContainer), Is.True));

        SiliconLawset original = default!;
        await Server.WaitPost(() => original = laws.GetLaws(borg).Clone());
        await SendBui(BorgUiKey.Key, new BorgResetChassisBuiMessage());
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(10)));
        await AwaitDoAfters();
        await Server.WaitAssertion(() =>
        {
            Assert.That(type.SelectedBorgType, Is.Null);
            Assert.That(type.SelectTypeAction, Is.Not.Null);
            Assert.That(chassis.ModuleCount, Is.Zero);
            Assert.That(chassis.SelectedModule, Is.Null);
            Assert.That(HandSys.EnumerateHeld(borg), Is.Empty);
            Assert.That(SEntMan.HasComponent<SecurityBorgAlertLevelAccessComponent>(borg), Is.False);
            Assert.That(SEntMan.GetComponent<ActiveRadioComponent>(borg).Channels, Is.EquivalentTo(type.InherentRadioChannels));
            Assert.That(chassis.BrainEntity, Is.EqualTo(brain));
            Assert.That(minds.GetMind(borg), Is.EqualTo(occupant));
            Assert.That(cell, Is.Not.Null);
            Assert.That(slots.GetItemOrNull(borg, "cell_slot"), Is.EqualTo(cell));
            Assert.That(SEntMan.EntityExists(extra), Is.True);

            SEntMan.EventBus.RaiseLocalEvent(borg, new BorgSelectTypeMessage("mining", "mining_default")
                { Actor = borg, UiKey = BorgSwitchableTypeUiKey.SelectBorgType });
            Assert.That(type.SelectTypeAction, Is.Null);
            Assert.That(chassis.ModuleCount, Is.GreaterThan(0));
            Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(original.Laws));

            // A permanently mounted bag goes away with its module, but its contents must survive.
            var modules = Server.System<BorgSystem>();
            string? Prototype(EntityUid id) => SEntMan.GetComponent<MetaDataComponent>(id).EntityPrototype?.ID;
            var mining = chassis.ModuleContainer.ContainedEntities.Single(id => Prototype(id) == "BorgModuleMining");
            modules.SelectModule(borg, mining);
            var bag = HandSys.EnumerateHeld(borg).Single(id => Prototype(id) == "BorgOreBag");
            var ore = SEntMan.SpawnAttachedTo("SteelOre1", MapData.GridCoords);
            Assert.That(Server.System<SharedStorageSystem>().Insert(bag, ore, out _, playSound: false), Is.True);
            modules.RemoveChassisModules((borg, chassis));
            Assert.That(containers.IsEntityInContainer(ore), Is.False);
        });
    }

    [Test]
    public async Task OnlyTheSelectedBorgAndItsBrainReceiveTheEditedBoard()
    {
        var borg = ToServer(await SpawnTarget("PlayerBorgBattery"));
        var other = ToServer(await Spawn("BorgChassisGeneric", PlayerCoords));
        var ai = ToServer(await Spawn("StationAiBrain", PlayerCoords));
        var tool = await LoadProgrammer("SyndicateCustomLawboard");
        var laws = Server.System<SiliconLawSystem>();
        var minds = Server.System<SharedMindSystem>();
        var containers = Server.System<SharedContainerSystem>();
        var chassis = SEntMan.GetComponent<BorgChassisComponent>(borg);
        var brain = chassis.BrainEntity!.Value;
        SiliconLawset previous = default!;
        SiliconLawset otherLaws = default!;
        SiliconLawset aiLaws = default!;
        await Server.WaitPost(() =>
        {
            previous = laws.GetLaws(borg).Clone();
            otherLaws = laws.GetLaws(other).Clone();
            aiLaws = laws.GetLaws(ai).Clone();
            minds.TransferTo(minds.CreateMind(null).Owner, borg);
        });
        await Interact();
        await Server.WaitAssertion(() => Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(previous.Laws), "Panel is locked"));
        await Server.WaitPost(() =>
        {
            OpenPanel(borg);
            Server.System<SharedUserInterfaceSystem>().OpenUi(tool, LawProgrammerUiKey.Key, SPlayer);
        });
        await Interact(awaitDoAfters: false);
        Assert.That(ActiveDoAfters.Single().Args.Delay, Is.EqualTo(TimeSpan.FromSeconds(1.5)));
        await Server.WaitPost(() => SEntMan.EnsureComponent<AiRemoteControllerComponent>(borg));
        await RunSeconds(2);
        await Server.WaitAssertion(() => Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(previous.Laws), "AI took over during upload"));
        await Server.WaitPost(() => SEntMan.RemoveComponent<AiRemoteControllerComponent>(borg));

        await Interact();
        await Server.WaitAssertion(() =>
        {
            var updated = laws.GetLaws(borg).Clone();
            Assert.That(updated.Laws.Select(l => l.LawString),
                Is.EqualTo(new[] { "law-obeyai", "law-antimov-1", "law-antimov-2", "law-antimov-3" }));
            Assert.That(laws.GetLaws(other).Laws, Is.EqualTo(otherLaws.Laws));
            Assert.That(laws.GetLaws(ai).Laws, Is.EqualTo(aiLaws.Laws));
            var ui = Server.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<LawProgrammerBuiState>(tool, LawProgrammerUiKey.Key, out var preview), Is.True);
            Assert.That(preview!.Laws, Is.EqualTo(updated.Laws.Skip(1)));

            var occupant = minds.GetMind(borg);
            Assert.That(containers.Remove(brain, chassis.BrainContainer), Is.True);
            Assert.That(minds.GetMind(brain), Is.EqualTo(occupant));
            Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(previous.Laws));
            Assert.That(containers.Insert(brain, chassis.BrainContainer), Is.True);
            Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(updated.Laws));
            laws.SetLaws(laws.GetLawset("NTDefault").Laws, borg);
            Assert.That(containers.Remove(brain, chassis.BrainContainer), Is.True);
            Assert.That(containers.Insert(brain, chassis.BrainContainer), Is.True);
            Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(laws.GetLawset("NTDefault").Laws), "A later upload takes precedence");
        });
    }

    [Test]
    public async Task ProgrammableMmiDoesNotRewriteTheNextOccupant()
    {
        var brain = ToServer(await SpawnTarget("MMIFilled"));
        await LoadProgrammer("NTDefaultCircuitBoard");
        var minds = Server.System<SharedMindSystem>();
        await Server.WaitPost(() => minds.TransferTo(minds.CreateMind(null).Owner, brain));
        await Interact();
        await Server.WaitAssertion(() =>
        {
            var borg = SEntMan.SpawnAttachedTo("BorgChassisGeneric", MapData.GridCoords);
            var slot = SEntMan.GetComponent<BorgChassisComponent>(borg).BrainContainer;
            var containers = Server.System<SharedContainerSystem>();
            var laws = Server.System<SiliconLawSystem>();
            var original = laws.GetLaws(borg).Clone();
            Assert.That(containers.Insert(brain, slot), Is.True);
            Assert.That(laws.GetLaws(borg).Laws.Skip(1), Is.EqualTo(laws.GetLawset("NTDefault").Laws));
            Assert.That(containers.Remove(brain, slot), Is.True);
            minds.TransferTo(minds.GetMind(brain)!.Value, null);
            minds.TransferTo(minds.CreateMind(null).Owner, brain);
            Assert.That(containers.Insert(brain, slot), Is.True);
            Assert.That(laws.GetLaws(borg).Laws, Is.EqualTo(original.Laws));
        });
    }
}
