// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Server._Pirate.Objectives.Components;
using Content.Server.Objectives;
using Content.Server.Objectives.Systems;
using Content.Shared._Pirate.Reputation;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Construction.Components;
using Content.Shared.Construction.EntitySystems;
using Content.Shared.Eye;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.SubFloor;
using Robust.Client.GameObjects;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Objectives;

[TestFixture]
public sealed class ReconContractTest
{
    [Test]
    public async Task ScanRequiresAgentAndMatchingItemAndPaysOnlyOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        var reputation = server.System<ReputationSystem>();
        Entity<ContractsComponent> contracts = default;
        EntityUid hypo = default;
        EntityUid scanner = default;

        await server.WaitAssertion(() =>
        {
            var agent = SpawnAgent(entities, map.GridCoords);
            contracts = agent.Contracts;
            var before = entities.Count<ReconContractComponent>();
            var mind = entities.GetComponent<MindComponent>(contracts.Owner);
            var rejected = server.System<ObjectivesSystem>().TryCreateObjective(contracts.Owner, mind, "TraitorContractScanHypospray");
            Assert.That(rejected, Is.Null);
            Assert.That(entities.Count<ReconContractComponent>(), Is.EqualTo(before));

            var contract = entities.Spawn("TraitorContractScanHypospray", MapCoordinates.Nullspace);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False, "The target does not exist.");

            hypo = entities.SpawnAttachedTo("Hypospray", map.GridCoords);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.True);
            scanner = entities.GetComponent<ReconContractComponent>(contract).Tool!.Value;
            entities.GetComponent<ReconToolComponent>(scanner).ScanDuration = TimeSpan.FromSeconds(0.1);
            Assert.That(server.System<SharedHandsSystem>().GetActiveItem(agent.Body), Is.EqualTo(scanner));

            bool Scan(EntityUid user, EntityUid target)
            {
                var interaction = new InteractUsingEvent(user, scanner, target, map.GridCoords);
                entities.EventBus.RaiseLocalEvent(target, interaction);
                return interaction.Handled;
            }

            Assert.That(Scan(SpawnAgent(entities, map.GridCoords).Body, hypo), Is.False);
            Assert.That(Scan(agent.Body, entities.SpawnAttachedTo("HandTeleporter", map.GridCoords)), Is.False);
            Assert.That(Scan(agent.Body, hypo), Is.True);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.False, "Scanning takes time.");
        });
        await server.WaitRunTicks(15);
        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(hypo), Is.True);
            Assert.That(entities.EntityExists(scanner), Is.False);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.True);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.False);
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.EqualTo(10));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OfficeRequiresOriginalBeaconAndPersonalInstallation()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var office = await pair.CreateTestMap();
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var (body, contracts) = SpawnAgent(entities, map.GridCoords);
            var other = SpawnAgent(entities, map.GridCoords);
            var reputation = server.System<ReputationSystem>();
            var contract = entities.Spawn("TraitorContractBugCMO", MapCoordinates.Nullspace);
            entities.SpawnAttachedTo("DefaultStationBeaconRDRoom", map.GridCoords);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False);
            entities.SpawnAttachedTo("DefaultStationBeaconCMORoom", office.GridCoords);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False, "Unrelated maps are not eligible.");
            entities.EnsureComponent<CEZLinkedGridComponent>(map.Grid.Owner).PeerGrids[1] = office.Grid.Owner;
            entities.EnsureComponent<CEZLinkedGridComponent>(office.Grid.Owner).PeerGrids[0] = map.Grid.Owner;
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.True);

            var bug = entities.GetComponent<ReconContractComponent>(contract).Tool!.Value;
            Assert.That(server.System<SharedHandsSystem>().TryDrop(body, bug), Is.True);
            var wrench = entities.SpawnAttachedTo("Wrench", map.GridCoords);
            var anchor = entities.GetComponent<AnchorableComponent>(bug);
            var anchoring = server.System<AnchorableSystem>();
            anchoring.AnchorEntity((bug, anchor), body, wrench);
            Assert.That(server.System<CodeConditionSystem>().IsCompleted(contract), Is.False, "Wrong deck.");
            anchoring.UnanchorEntity((bug, anchor), body, wrench);
            var transform = server.System<SharedTransformSystem>();
            foreach (var entity in new[] { body, other.Body, bug, wrench })
                transform.SetCoordinates(entity, office.GridCoords);
            anchoring.AnchorEntity((bug, anchor), other.Body, wrench);
            Assert.That(entities.GetComponent<TransformComponent>(bug).Anchored, Is.True);
            Assert.That(server.System<CodeConditionSystem>().IsCompleted(contract), Is.False);
            anchoring.UnanchorEntity((bug, anchor), body, wrench);
            anchoring.AnchorEntity((bug, anchor), body, wrench);

            var maps = server.System<SharedMapSystem>();
            var floor = new Tile(server.ResolveDependency<ITileDefinitionManager>()["FloorSteel"].TileId);
            var appearance = server.System<SharedAppearanceSystem>();
            void AssertCovered(bool expected)
            {
                Assert.That(appearance.TryGetData<bool>(bug, SubFloorVisuals.Covered, out var covered), Is.True);
                Assert.That(covered, Is.EqualTo(expected));
                var mask = entities.GetComponent<MetaDataComponent>(bug).VisibilityMask;
                Assert.That((mask & (int) VisibilityFlags.Subfloor) != 0, Is.EqualTo(expected));
                var attempt = new UnanchorAttemptEvent(body, wrench);
                entities.EventBus.RaiseLocalEvent(bug, attempt);
                Assert.That(attempt.Cancelled, Is.EqualTo(expected));
            }

            AssertCovered(false);
            maps.SetTile(office.Grid, office.Tile.GridIndices, floor);
            AssertCovered(true);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.True);
            maps.SetTile(office.Grid, office.Tile.GridIndices, office.Tile.Tile);
            AssertCovered(false);

            anchoring.UnanchorEntity((bug, anchor), body, wrench);
            maps.SetTile(office.Grid, office.Tile.GridIndices, floor);
            var mount = new AnchorAttemptEvent(body, wrench);
            entities.EventBus.RaiseLocalEvent(bug, mount);
            Assert.That(mount.Cancelled, Is.False, "A bug can still be installed in plain sight.");
            anchoring.AnchorEntity((bug, anchor), body, wrench);
            Assert.That(entities.GetComponent<TransformComponent>(bug).Anchored, Is.True);
            AssertCovered(false);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RemovingCoverComponentRestoresBugSprite(bool scannerRevealed)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var entities = client.EntMan;
            var bug = entities.SpawnEntity("SyndicateBug", MapCoordinates.Nullspace);
            var sprite = entities.GetComponent<SpriteComponent>(bug);
            var depth = sprite.DrawDepth;
            var appearance = client.System<AppearanceSystem>();
            entities.EnsureComponent<SubFloorHideComponent>(bug);
            appearance.SetData(bug, SubFloorVisuals.Covered, true);
            appearance.SetData(bug, SubFloorVisuals.ScannerRevealed, scannerRevealed);
            appearance.OnChangeData(bug, sprite);
            Assert.That(sprite.Visible, Is.EqualTo(scannerRevealed));
            Assert.That(sprite[0].Visible, Is.EqualTo(scannerRevealed));
            Assert.That(sprite.DrawDepth != depth, Is.EqualTo(scannerRevealed));

            // A forced unanchor can remove SubFloorHide before the next appearance update.
            entities.RemoveComponent<SubFloorHideComponent>(bug);
            Assert.That(sprite.Visible, Is.True);
            Assert.That(sprite[0].Visible, Is.True);
            Assert.That(sprite.DrawDepth, Is.EqualTo(depth));
            entities.DeleteEntity(bug);
        });
        await pair.CleanReturnAsync();
    }

    private static (EntityUid Body, Entity<ContractsComponent> Contracts) SpawnAgent(
        IEntityManager entities, EntityCoordinates coords)
    {
        var body = entities.SpawnAttachedTo("MobHuman", coords);
        var minds = entities.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind.Owner, body, mind: mind.Comp);
        var roles = entities.System<SharedRoleSystem>();
        roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");
        roles.MindAddRole(mind.Owner, "MindRoleTraitor", silent: true);
        return (body, (mind.Owner, entities.EnsureComponent<ContractsComponent>(mind.Owner)));
    }
}
