// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Content.Goobstation.Common.Body;
using Content.Server._Pirate.Bitrunning;
using Content.Server.Ghost;
using Content.Server.Mind;
using Content.Server.NPC.HTN;
using Content.Server.Polymorph.Systems;
using Content.Shared.Polymorph;
using Content.Server.Power.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Buckle;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Movement.Pulling.Systems;
using Content.Shared.NPC;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Tag;
using Content.Shared.Verbs;
using Robust.Shared.Enums;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Maths;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningTest
{
    private static readonly ProtoId<TagPrototype> DoorBumpOpener = "DoorBumpOpener";

    // NonGameMapsLoadableTest already loads every domain. Check the actual components before it deletes the grid.
    internal static HashSet<ResPath> DomainPaths()
    {
        var domains = PirateQuantumConsoleDomainState.Domains;
        var paths = domains.Select(d => new ResPath($"/Maps/_Pirate/VirtualDomains/{d.Id}.yml")).ToHashSet();
        Assert.That(domains.Count, Is.EqualTo(25));
        Assert.That(paths, Has.Count.EqualTo(domains.Count), "Domain IDs must be unique.");
        return paths;
    }

    internal static void CheckDomain(IEntityManager em, ResPath path, HashSet<Entity<MapGridComponent>> grids)
    {
        Assert.That(grids, Has.Count.EqualTo(1), path.ToString());
        if (grids.Count != 1)
            return;

        var grid = grids.Single().Owner;
        bool OnGrid(EntityUid uid) => em.GetComponent<TransformComponent>(uid).GridUid == grid;
        Assert.That(em.AllEntityUids<PirateBitrunningSpawnMarkerComponent>().Count(OnGrid), Is.EqualTo(3), path.ToString());
        Assert.That(em.AllEntityUids<PirateBitrunningExitMarkerComponent>().Any(OnGrid), Is.True, path.ToString());
        Assert.That(em.AllEntityUids<PirateBitrunningDeliveryPointComponent>().Any(OnGrid), Is.True, path.ToString());
        Assert.That(em.AllEntityUids<PirateBitrunningCrateComponent>().Count(OnGrid), Is.EqualTo(1), path.ToString());
    }

    [TestCase("gondola_asteroid")]
    [TestCase("xeno_nest")]
    public async Task OneRewardAndReturnToBody(string domainId)
    {
        var reconnect = domainId == "xeno_nest";
        // Use the real ticker so the pool resets the cooldown and synchronizes both peers between rounds.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var player = pair.Player!;
        var observer = reconnect ? await server.AddDummySession("HostViewer") : null;
        var minds = server.System<MindSystem>();
        var transform = server.System<SharedTransformSystem>();
        var running = server.System<PirateBitrunningSystem>();
        var buckle = server.System<SharedBuckleSystem>();
        var domain = PirateQuantumConsoleDomainState.Domains.Single(d => d.Id == domainId);
        EntityUid user = default, avatar = default, console = default, mind = default, virtualMap = default, pod = default;
        EntityUid forge = default;

        EntityCoordinates Tile(int x) => new(map.Grid.Owner, x + 0.5f, 0.5f);

        Verb SafeExit() => server.System<SharedVerbSystem>().GetLocalVerbs(avatar, avatar, typeof(Verb))
            .SingleOrDefault(verb => verb.Text == Loc.GetString("pirate-bitrunner-domain-safe-exit"));

        EntityUid Machine(string id, int x)
        {
            var uid = em.SpawnAttachedTo(id, Tile(x));
            var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
            power.NeedsPower = false;
            power.Powered = true;
            return uid;
        }

        await server.WaitAssertion(() =>
        {
            // A solid console or server on the same tile would push the occupant out of the pod.
            for (var i = 1; i <= 5; i++)
                server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(i, 0), map.Tile.Tile);

            var relay = Machine("PirateQuantumServer", 0);
            var online = new PowerChangedEvent(true, 1);
            em.EventBus.RaiseLocalEvent(relay, ref online);
            console = Machine("PirateQuantumConsole", 1);
            forge = Machine("PirateByteforge", 2);
            Machine("PirateByteforge", 5); // A remote forge cannot take over delivery during an outage.
            pod = Machine("PirateNetpod", 3);
            var config = em.GetComponent<PirateNetpodComponent>(pod);
            config.EnterDelay = config.ExitDelay = TimeSpan.Zero;
            user = em.SpawnAttachedTo("MobHuman", Tile(4));
            mind = minds.CreateMind(player.UserId, player.Name).Owner;
            minds.TransferTo(mind, user);
            var pda = em.SpawnAttachedTo("PirateBitrunnerPDA", Tile(4));
            Assert.That(server.System<InventorySystem>().TryEquip(user, pda, "id", force: true), Is.True);
            if (reconnect)
            {
                var chip = em.SpawnAttachedTo("PirateBitrunnerDodgeChip", Tile(4));
                Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, chip), Is.True);
                em.EventBus.RaiseLocalEvent(chip, new UseInHandEvent(user));
                Assert.That(em.HasComponent<PirateBitrunningDodgeComponent>(user), Is.True);
            }
            Assert.That(buckle.TryBuckle(user, user, pod, popup: false), Is.False);
            Assert.That(running.EnsureMap(console, domain), Is.True);
            em.GetComponent<PirateQuantumConsoleComponent>(console).ActiveDomain = domain.Id;
            EntityUid? queen = null;
            if (domainId == "xeno_nest")
            {
                queen = em.AllEntityUids<HTNComponent>().First(uid =>
                    em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID == "MobXenomorphQueenDungeon");
                Assert.That(em.HasComponent<ActiveNPCComponent>(queen.Value), Is.False);
            }
            var receiver = em.GetComponent<ApcPowerReceiverComponent>(pod);
            receiver.Powered = false;
            Assert.That(buckle.TryBuckle(user, user, pod, popup: false), Is.False);
            receiver.Powered = true;
            Assert.That(buckle.TryBuckle(user, user, pod), Is.True);
            if (queen is { } enemy)
                Assert.That(em.HasComponent<ActiveNPCComponent>(enemy), Is.True);
            avatar = em.GetComponent<PirateBitrunningSessionComponent>(user).Avatar;
            Assert.That(em.HasComponent<PirateBitrunningDodgeComponent>(avatar), Is.EqualTo(reconnect));
            Assert.That(server.System<InventorySystem>().TryGetSlotEntity(avatar, "belt", out var meter), Is.True);
            Assert.That(em.HasComponent<PirateBitrunningHostMeterComponent>(meter!.Value), Is.True);
            Assert.That(player.AttachedEntity, Is.EqualTo(avatar));
            virtualMap = em.GetComponent<TransformComponent>(avatar).MapUid!.Value;
            Assert.That(virtualMap, Is.Not.EqualTo(map.MapUid));

            if (observer != null)
            {
                if (observer.Status == SessionStatus.Connected)
                    server.PlayerMan.JoinGame(observer);
                var tiles = server.System<SharedMapSystem>();
                tiles.SetTile(map.Grid, new Vector2i(6, 0), map.Tile.Tile);
                tiles.SetTile(map.Grid, new Vector2i(7, 0), map.Tile.Tile);
                var monitor = Machine("PirateHostMonitor", 6);
                var viewer = em.SpawnAttachedTo("MobHuman", Tile(7));
                server.PlayerMan.SetAttachedEntity(observer, viewer);
                var ui = server.System<SharedUserInterfaceSystem>();
                const PirateQuantumConsoleUiKey key = PirateQuantumConsoleUiKey.Key;
                var host = em.GetComponent<PirateQuantumConsoleComponent>(console);
                host.Broadcast = true;
                ui.OpenUi(monitor, key, viewer);
                Assert.That(ui.IsUiOpen(monitor, key, viewer), Is.True);
                var request = new PirateQuantumWatchMessage(em.GetNetEntity(avatar)) { Actor = viewer, UiKey = key };
                em.EventBus.RaiseLocalEvent(monitor, request);
                var eye = observer.ViewSubscriptions.Single(uid => em.GetComponent<TransformComponent>(uid).ParentUid == avatar);
                Assert.That(em.HasComponent<EyeComponent>(eye), Is.True);
                ui.CloseUi(monitor, key, viewer);
                Assert.That(observer.ViewSubscriptions, Does.Not.Contain(eye));
                host.Broadcast = false;
            }

            if (domainId == "gondola_asteroid")
            {
                var gondola = server.System<PolymorphSystem>().PolymorphEntity(avatar, new PolymorphConfiguration
                {
                    Entity = "PirateGondola",
                    Forced = true,
                    Duration = 120,
                    RevertOnDelete = true,
                    Inventory = PolymorphInventoryChange.Drop,
                });
                Assert.That(gondola, Is.Not.Null);
                avatar = gondola!.Value;
                Assert.That(server.System<TagSystem>().HasTag(avatar, DoorBumpOpener), Is.True);
                Assert.That(player.AttachedEntity, Is.EqualTo(avatar));
                Assert.That(minds.GetMind(user), Is.EqualTo(mind));
            }

            if (reconnect)
            {
                Assert.That(SafeExit(), Is.Null, "The runner must use the exit marker before winning.");
                config.DisconnectFullHealthTime = config.DisconnectHealTime = TimeSpan.FromSeconds(0.1);
                config.DisconnectStunTime = TimeSpan.FromSeconds(0.1);
                var exit = em.AllEntityUids<PirateBitrunningExitMarkerComponent>().First();
                transform.SetCoordinates(avatar, em.GetComponent<TransformComponent>(exit).Coordinates);
            }
        });

        if (reconnect)
        {
            await pair.RunTicksSync(30);
            await server.WaitAssertion(() =>
            {
                Assert.That(player.AttachedEntity, Is.EqualTo(user));
                Assert.That(em.HasComponent<PirateBitrunningAvatarComponent>(avatar), Is.False);
                Assert.That(buckle.TryBuckle(user, user, pod), Is.True);
                Assert.That(player.AttachedEntity, Is.EqualTo(avatar));
                Assert.That(running.RemainingAvatars, Is.EqualTo(2));
                Assert.That(em.HasComponent<PirateBitrunningDodgeComponent>(avatar), Is.True);
                em.GetComponent<PirateBitrunningSessionComponent>(user).NextExitAttempt = TimeSpan.Zero;
                var start = em.AllEntityUids<PirateBitrunningSpawnMarkerComponent>().First();
                transform.SetCoordinates(avatar, em.GetComponent<TransformComponent>(start).Coordinates);
            });
        }

        await server.WaitAssertion(() =>
        {
            var crate = em.AllEntityUids<PirateBitrunningCrateComponent>().Single();
            // Stay outside the adjacent exit's radius until the cache has been handed in.
            var goal = em.AllEntityUids<PirateBitrunningDeliveryPointComponent>()
                .OrderBy(uid => em.GetComponent<TransformComponent>(uid).LocalPosition.X).First();
            var destination = em.GetComponent<TransformComponent>(goal).Coordinates;
            transform.SetCoordinates(crate, destination);
            if (reconnect)
            {
                server.System<SharedPowerReceiverSystem>().SetPowerDisabled(forge, true);
                em.GetComponent<ApcPowerReceiverComponent>(forge).Powered = false;
            }
            if (domainId == "gondola_asteroid")
            {
                transform.SetCoordinates(avatar, destination.Offset(Vector2.UnitY));
                Assert.That(server.System<PullingSystem>().TryStartPull(avatar, crate), Is.True);
            }
        });
        if (reconnect)
        {
            await pair.RunTicksSync(12);
            await server.WaitAssertion(() =>
            {
                Assert.That(em.AllEntityUids<PirateBitrunningRewardComponent>(), Is.Empty);
                Assert.That(em.AllEntityUids<PirateBitrunningCrateComponent>(), Has.Length.EqualTo(1));
                Assert.That(running.Grades, Is.Empty);
                server.System<SharedPowerReceiverSystem>().SetPowerDisabled(forge, false);
                em.GetComponent<ApcPowerReceiverComponent>(forge).Powered = true;
            });
        }
        await pair.RunTicksSync(12);

        await server.WaitAssertion(() =>
        {
            var state = em.GetComponent<PirateQuantumConsoleComponent>(console);
            Assert.That(running.ActiveConsole, Is.EqualTo(console), "The domain shut down before delivery.");
            Assert.That(player.AttachedEntity, Is.EqualTo(avatar), "The netpod disconnected its occupant before delivery.");
            Assert.That(state.Completed, Is.True);
            Assert.That(running.Grades[domainId], Is.EqualTo(domainId == "gondola_asteroid" ? "A" : "S"));
            Assert.That(em.GetComponent<PirateQuantumServerComponent>(state.Server!.Value).Stars, Is.EqualTo(domain.Reward));
            Assert.That(em.GetComponent<PirateBitrunnerPointsComponent>(mind).Balance, Is.EqualTo(150 * domain.Reward));
            var reward = em.AllEntityUids<PirateBitrunningRewardComponent>().Single();
            Assert.That(em.GetComponent<MetaDataComponent>(reward).EntityPrototype?.ID, Is.EqualTo(domainId == "xeno_nest" ? "PirateLootCrateDecryptedTier4" : "PirateLootCrateDecryptedGondola"));
            Assert.That(em.GetComponent<TransformComponent>(reward).MapUid, Is.EqualTo(map.MapUid));
            Assert.That(running.EnsureMap(console, domain), Is.False);

            if (reconnect)
            {
                var leave = SafeExit();
                Assert.That(leave, Is.Not.Null);
                leave!.Act!();
                Assert.That(player.AttachedEntity, Is.EqualTo(user));
            }
            else
            {
                var exit = em.AllEntityUids<PirateBitrunningExitMarkerComponent>().First();
                transform.SetCoordinates(avatar, em.GetComponent<TransformComponent>(exit).Coordinates);
            }
        });
        await pair.RunTicksSync(15);

        await server.WaitAssertion(() =>
        {
            Assert.That(minds.GetMind(player.UserId), Is.EqualTo(mind));
            Assert.That(player.AttachedEntity, Is.EqualTo(user));
            Assert.That(em.HasComponent<PirateBitrunningSessionComponent>(user), Is.False);
            Assert.That(em.Deleted(avatar), Is.True);
            Assert.That(em.Deleted(virtualMap), Is.True);
            Assert.That(running.ActiveConsole, Is.Null);
            Assert.That(em.AllEntityUids<PirateBitrunningRewardComponent>().Length, Is.EqualTo(1));

            Assert.That(running.NextLoad, Is.GreaterThan(TimeSpan.Zero));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase("ghost")]
    [TestCase("debrain")]
    [TestCase("delete")]
    public async Task EmergencyDisconnectReturnsTheVisitingMind(string disconnect)
    {
        // These events only need a visiting mind, not another domain, reward and connected client.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var player = await server.AddDummySession($"Runner_{disconnect}");
        var em = server.EntMan;
        var minds = server.System<MindSystem>();
        EntityUid avatar = default;
        await server.WaitAssertion(() =>
        {
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var mind = minds.CreateMind(player.UserId, player.Name).Owner;
            minds.TransferTo(mind, user);
            var session = em.AddComponent<PirateBitrunningSessionComponent>(user);
            session.Mind = mind;
            session.Avatar = avatar;
            em.AddComponent<PirateBitrunningAvatarComponent>(avatar).OwnerBody = user;
            em.AddComponent<PirateBitrunningCombatantComponent>(avatar);
            minds.Visit(mind, avatar);
            Assert.That(player.AttachedEntity, Is.EqualTo(avatar));

            if (disconnect == "ghost")
            {
                var polymorph = server.System<PolymorphSystem>();
                var drake = polymorph.PolymorphEntity(avatar, "PirateBitrunnerDrake");
                Assert.That(drake, Is.Not.Null);
                avatar = drake!.Value;
                Assert.That(player.AttachedEntity, Is.EqualTo(avatar));
                Assert.That(polymorph.PolymorphEntity(avatar, "PirateBitrunnerPolarBear"), Is.Null);
                Assert.That(server.System<GhostSystem>().OnGhostAttempt(mind, canReturnGlobal: true), Is.True);
            }
            else if (disconnect == "debrain")
            {
                var removal = new BeforeBrainRemovedEvent();
                em.EventBus.RaiseLocalEvent(avatar, ref removal);
                Assert.That(removal.Blocked, Is.True);
            }
            else
                em.DeleteEntity(avatar);

            Assert.That(minds.GetMind(player.UserId), Is.EqualTo(mind));
            Assert.That(player.AttachedEntity, Is.EqualTo(user));
            Assert.That(em.HasComponent<PirateBitrunningSessionComponent>(user), Is.False);
        });
        await server.WaitRunTicks(1);
        await server.WaitAssertion(() => Assert.That(em.Deleted(avatar), Is.True));
        await pair.CleanReturnAsync();
    }
}
