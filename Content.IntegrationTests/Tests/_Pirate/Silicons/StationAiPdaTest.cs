// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._DV.CartridgeLoader.Cartridges;
using Content.Server._Pirate.NanoChat;
using Content.Server._Pirate.StationAi;
using Content.Server.Access.Components;
using Content.Server.CartridgeLoader;
using Content.Shared._DV.NanoChat;
using Content.Shared._Pirate.StationAi;
using Content.Shared.Access.Components;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.PDA;
using Content.Shared.Radio.Components;
using Content.Shared.Silicons.StationAi;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Silicons;

[TestFixture]
public sealed class StationAiPdaTest
{
    [Test]
    public async Task PrivatePdaAndNumberFollowTheBrainBetweenCores()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var containers = server.System<SharedContainerSystem>();
            var ui = server.System<SharedUserInterfaceSystem>();
            var firstCore = em.SpawnEntity("PlayerStationAiEmpty", map.GridCoords);
            var secondCore = em.SpawnEntity("PlayerStationAiEmpty", map.GridCoords);
            var brain = em.SpawnEntity("StationAiBrain", map.GridCoords);
            var other = em.SpawnEntity("StationAiBrain", map.GridCoords);
            var intellicard = em.SpawnEntity("Intellicard", map.GridCoords);

            void Move(EntityUid ai, EntityUid holder)
                => Assert.That(containers.Insert(ai, containers.GetContainer(holder, StationAiHolderComponent.Container)), Is.True);

            Move(brain, firstCore);
            var slot = containers.GetContainer(brain, StationAiPdaOwnerComponent.Container);
            var device = slot.ContainedEntities.Single();
            Assert.That(em.HasComponent<StationAiPdaComponent>(device), Is.True);
            var pda = em.GetComponent<PdaComponent>(device);
            var id = pda.ContainedId!.Value;
            var nano = em.GetComponent<NanoChatCardComponent>(id);
            var number = nano.Number;
            Assert.That(number, Is.Not.Null);
            Assert.That(em.HasComponent<PresetIdCardComponent>(id), Is.False);
            Assert.That(nano.PdaUid, Is.EqualTo(device));
            Assert.That(pda.PdaOwner, Is.EqualTo(brain));
            Assert.That(server.System<CartridgeLoaderSystem>().GetAvailablePrograms(device)
                .Count(net => em.HasComponent<NanoChatCartridgeComponent>(em.GetEntity(net))), Is.EqualTo(1));
            Assert.That(containers.CanRemove(device, slot), Is.False);
            Assert.That(containers.CanRemove(id, containers.GetContainer(device, PdaComponent.PdaIdSlotId)), Is.False);
            Assert.That(server.System<ItemSlotsSystem>().TryEject(device, PdaComponent.PdaIdSlotId, brain, out _), Is.False);

            var action = server.System<SharedActionsSystem>().GetActions(brain)
                .Single(a => em.GetComponent<MetaDataComponent>(a.Owner).EntityPrototype?.ID == "ActionOpenPDA");
            var open = (OpenPDAUIEvent) em.GetComponent<InstantActionComponent>(action.Owner).Event!;
            open.Performer = brain;
            em.EventBus.RaiseLocalEvent(brain, open);
            Assert.That(open.Handled, Is.True);
            Assert.That(ui.IsUiOpen(device, PdaUiKey.Key, brain), Is.True);
            server.System<MetaDataSystem>().SetEntityName(brain, "ALPHA");
            Assert.That(em.GetComponent<IdCardComponent>(id).FullName, Is.EqualTo("ALPHA"));

            var network = server.System<NanoChatNetworkSystem>();
            var peer = em.SpawnEntity("PassengerPDA", map.GridCoords);
            Assert.That(em.HasComponent<StationAiPdaComponent>(peer), Is.False);
            Assert.That(network.CanOrdinaryReach(network.BuildTopology(), peer, device), Is.False);
            em.AddComponent<TelecomServerComponent>(em.SpawnEntity(null, map.GridCoords));
            var topology = network.BuildTopology();
            Assert.That(network.CanOrdinaryReach(topology, peer, device), Is.True);
            Assert.That(network.IsSyndicateDevice(device), Is.False);
            Assert.That(network.IsAdminDevice(device), Is.False);

            Move(brain, intellicard);
            Assert.That(ui.IsUiOpen(device, PdaUiKey.Key), Is.False);
            Assert.That(network.CanOrdinaryReach(topology, peer, device), Is.False);
            // A failed return from a hijacked mech can leave the held marker without a core.
            em.EnsureComponent<StationAiHeldComponent>(brain);
            Assert.That(network.CanOrdinaryReach(topology, peer, device), Is.False);
            em.RemoveComponent<StationAiHeldComponent>(brain);
            Move(other, firstCore);
            var otherDevice = containers.GetContainer(other, StationAiPdaOwnerComponent.Container).ContainedEntities.Single();
            Assert.That(otherDevice, Is.Not.EqualTo(device));
            var otherId = em.GetComponent<PdaComponent>(otherDevice).ContainedId!.Value;
            Assert.That(em.GetComponent<NanoChatCardComponent>(otherId).Number, Is.Not.EqualTo(number));

            Move(brain, secondCore);
            Assert.That(slot.ContainedEntities.Single(), Is.EqualTo(device));
            Assert.That(pda.ContainedId, Is.EqualTo(id));
            Assert.That(nano.Number, Is.EqualTo(number));
            Assert.That(network.CanOrdinaryReach(topology, peer, device), Is.True);
            var attempt = new BoundUserInterfaceMessageAttempt(other, device, PdaUiKey.Key, new PdaRequestUpdateInterfaceMessage());
            em.EventBus.RaiseLocalEvent(device, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
