// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Linq;
using System.Numerics;
using Content.Pirate.Server.AntagTricks;
using Content.Server._Pirate.AntagTricks;
using Content.Server._Pirate.Photo;
using Content.Server.Destructible;
using Content.Server.GameTicking;
using Content.Server.RoundEnd;
using Content.Server.Station.Systems;
using Content.Server.StationEvents;
using Content.Server.StationRecords.Systems;
using Content.Shared._Goobstation.Wizard.FadingTimedDespawn;
using Content.Shared.CCVar;
using Content.Shared.Charges.Systems;
using Content.Shared.Flash.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.NPC.Components;
using Content.Shared.StationRecords;
using Content.Shared.Trigger.Systems;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.AntagTricks;

[TestFixture]
public sealed class AntagEquipmentTest
{
    [TestPrototypes]
    private const string Prototypes = """
        - type: entity
          id: TestDisruptorStation
          components:
          - type: StationJobs
            availableJobs:
              Botanist: [3, 3]
          - type: StationEventEligible
          - type: StationRecords
          - type: StationData
        """;

    [Test]
    public async Task ProjectorsShareSitesButNotEngineeringCooldown()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var tiles = server.System<SharedMapSystem>();
            var here = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            var other = here.Offset(new Vector2(2, 0));
            tiles.SetTile(map.Grid.Owner, map.Grid.Comp, other, map.Tile.Tile);
            var user = em.SpawnEntity("MobHuman", here);
            var first = em.SpawnEntity("ADTSyndiHoloprojectorField", here);
            var second = em.SpawnEntity("ADTSyndiHoloprojectorField", here);
            var normal = em.SpawnEntity("HoloprojectorField", here);

            bool Place(EntityUid projector, EntityCoordinates where)
            {
                var attempt = new BeforeRangedInteractEvent(user, projector, null, where, true);
                em.EventBus.RaiseLocalEvent(projector, attempt);
                return attempt.Handled;
            }

            Assert.That(Place(first, here), Is.True);
            var sign = em.GetComponent<RedProjectorComponent>(first).Field!.Value;
            Assert.That((int) server.System<DestructibleSystem>().DestroyedAt(sign), Is.EqualTo(60));
            Assert.That(Place(first, other), Is.False);
            Assert.That(Place(normal, here), Is.False);
            em.DeleteEntity(sign);
            Assert.That(Place(second, here), Is.False);
            Assert.That(Place(normal, here), Is.True);
            Assert.That(Place(first, other), Is.True);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task FlashRequiresArmedHeldCameraAndSuccessfulPrint()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var camera = em.SpawnEntity("TravelCamera", map.GridCoords);
            var standard = em.SpawnEntity("PhotoCameraFilled", map.GridCoords);
            Assert.That(em.HasComponent<SouvenirCameraComponent>(standard), Is.False);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, camera), Is.True);
            int Remaining() => server.System<SharedChargesSystem>().GetCurrentCharges(camera);
            void Photo(EntityUid actor) => em.EventBus.RaiseEvent(EventSource.Local,
                new PhotoCameraTakeImageEvent(camera, actor, default, 1f));

            Photo(user);
            Assert.That(Remaining(), Is.EqualTo(2));
            var toggle = server.System<SharedVerbSystem>().GetLocalVerbs(camera, user, typeof(AlternativeVerb))
                .Single(v => v.Text == Loc.GetString("pirate-camera-flash-enable"));
            toggle.Act!();
            Photo(standard);
            Assert.That(Remaining(), Is.EqualTo(2));
            Photo(user);
            Assert.That(Remaining(), Is.EqualTo(1));
            Assert.That(em.HasComponent<FlashedComponent>(user), Is.True);
            Photo(user);
            Photo(user);
            Assert.That(Remaining(), Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task CompressedGorillasAreTemporaryHostileAndCapped()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        for (var i = 1; i <= 3; i++)
        {
            await server.WaitPost(() =>
            {
                var grenade = em.SpawnEntity("ApeGrenade", map.GridCoords);
                server.System<TriggerSystem>().Trigger(grenade, key: "timer");
            });
            await server.WaitRunTicks(3);
            await server.WaitAssertion(() =>
            {
                var apes = em.EntityQuery<GrenadeGorillaComponent, NpcFactionMemberComponent, FadingTimedDespawnComponent>().ToList();
                Assert.That(apes, Has.Count.EqualTo(Math.Min(6, i * 3)));
                foreach (var (_, faction, despawn) in apes)
                {
                    Assert.That(faction.HostileFactions.Select(f => f.Id), Does.Contain("NanoTrasen"));
                    Assert.That(faction.HostileFactions.Select(f => f.Id), Does.Contain("Syndicate"));
                    Assert.That(despawn.Lifetime, Is.InRange(118f, 120f));
                }
            });
        }
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DisruptorHonoursSchedulerEvacuationAndOtherDevices()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { DummyTicker = false, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitRunTicks(3);
        await server.WaitAssertion(() =>
        {
            var events = server.System<EventManagerSystem>();
            var ticker = server.System<GameTicker>();
            var end = server.System<RoundEndSystem>();
            var charges = server.System<SharedChargesSystem>();
            var station = em.SpawnAttachedTo("TestDisruptorStation", map.GridCoords);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var first = em.SpawnEntity("SyndicateDisruptor", map.GridCoords);
            var second = em.SpawnEntity("SyndicateDisruptor", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, first), Is.True);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, second), Is.True);
            ticker.StartGameRule("BasicStationEventScheduler");
            events.PlayerCountBias = 100;
            events.EventSpeedup = 100000f;
            void Activate(EntityUid device, string action) =>
                server.System<SharedVerbSystem>().GetLocalVerbs(device, user, typeof(Verb))
                    .Single(v => v.Text == Loc.GetString(action)).Act!();

            server.CfgMan.SetCVar(CCVars.EventsEnabled, true);
            Activate(first, "pirate-disruptor-clerical");
            Assert.That(charges.GetCurrentCharges(first), Is.EqualTo(1));
            server.System<StationRecordsSystem>().AddRecordEntry(station, new GeneralStationRecord { Name = "Test" });
            server.CfgMan.SetCVar(CCVars.EventsEnabled, false);
            Activate(first, "pirate-disruptor-clerical");
            server.CfgMan.SetCVar(CCVars.EventsEnabled, true);
            events.SectorBlockedEvents.Add("ClericalError");
            Activate(first, "pirate-disruptor-clerical");
            events.SectorBlockedEvents.Remove("ClericalError");
            end.ExpectedCountdownEnd = TimeSpan.FromMinutes(5);
            Activate(first, "pirate-disruptor-clerical");
            Assert.That(charges.GetCurrentCharges(first), Is.EqualTo(1));
            end.ExpectedCountdownEnd = null;
            Activate(first, "pirate-disruptor-clerical");
            Assert.That(charges.GetCurrentCharges(first), Is.Zero);
            Assert.That(ticker.IsGameRuleAdded("ClericalError"), Is.True);
            Assert.That(em.HasComponent<DisruptorCooldownComponent>(station), Is.True);
            Assert.That(em.EntityQuery<DisruptorTargetComponent>().Single().Station, Is.EqualTo(station));
            server.System<StationJobsSystem>().TrySetJobSlot(station, "Botanist", 3, createSlot: true);
            Activate(second, "pirate-disruptor-bureaucratic");
            Assert.That(charges.GetCurrentCharges(second), Is.EqualTo(1));
            Assert.That(ticker.IsGameRuleAdded("BureaucraticError"), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
