// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.IntegrationTests.Tests.Interaction;
using Content.Shared._Pirate.GPS;
using Content.Pirate.Server.GPS;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Trigger;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class GpsPartnerTest
{
    [Test]
    public async Task RequiresMutualTrackingAndSameMapWithIndependentCooldowns()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var elsewhere = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<GpsPartnerSystem>();
            var containers = server.System<SharedContainerSystem>();
            Entity<GPSComponent> Device(EntityUid wearer)
            {
                var gps = em.SpawnAttachedTo("HandheldGPSBasic", map.GridCoords);
                var bag = em.SpawnAttachedTo(null, map.GridCoords);
                Assert.That(containers.Insert(bag, containers.EnsureContainer<ContainerSlot>(wearer, "test-bag")), Is.True);
                Assert.That(containers.Insert(gps, containers.EnsureContainer<ContainerSlot>(bag, "test-gps")), Is.True);
                var comp = em.GetComponent<GPSComponent>(gps);
                comp.Enabled = true;
                return (gps, comp);
            }

            var miner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var partner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var a = Device(miner);
            var b = Device(partner);
            a.Comp.TrackedEntity = em.GetNetEntity(b.Owner);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            b.Comp.TrackedEntity = em.GetNetEntity(a.Owner);
            b.Comp.Enabled = false;
            Assert.That(system.TrySend(a, miner, false), Is.False);
            b.Comp.Enabled = true;
            Assert.That(system.TrySend(a, partner, false), Is.False);
            var transform = server.System<SharedTransformSystem>();
            transform.SetMapCoordinates(partner, elsewhere.MapCoords);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            transform.SetMapCoordinates(partner, map.MapCoords);
            Assert.That(system.TrySend(a, miner, false), Is.True);
            Assert.That(system.TrySend(a, miner, false), Is.False);
            var implant = em.SpawnAttachedTo("DeathRattleLavalandImplant", map.GridCoords);
            server.System<MobStateSystem>().ChangeMobState(miner, MobState.Critical);
            var trigger = new TriggerEvent(miner);
            em.EventBus.RaiseLocalEvent(implant, ref trigger);
            Assert.That(trigger.Handled, Is.True);
            Assert.That(em.GetComponent<GpsPartnerCooldownComponent>(a.Owner).NextAutomatic, Is.GreaterThan(server.Timing.CurTime));
            Assert.That(system.TrySend(a, miner, true), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}

public sealed class GpsPartnerInterfaceTest : InteractionTest
{
    protected override string PlayerPrototype => "MobHuman";

    [Test]
    public async Task ManualButtonHonorsCooldownAndNeverTurnsOnPublicDistress()
    {
        var sender = await PlaceInHands("HandheldGPSBasic");
        NetEntity partnerGps = default;
        await Server.WaitAssertion(() =>
        {
            var coords = SEntMan.GetCoordinates(PlayerCoords);
            var partner = SEntMan.SpawnAttachedTo("MobHuman", coords);
            var receiver = SEntMan.SpawnAttachedTo("HandheldGPSBasic", coords);
            var containers = Server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(receiver, containers.EnsureContainer<ContainerSlot>(partner, "test-receiver")), Is.True);
            var gps = SEntMan.GetComponent<GPSComponent>(receiver);
            gps.TrackedEntity = sender;
            gps.Enabled = true;
            partnerGps = SEntMan.GetNetEntity(receiver);
        });
        await UseInHand();
        await RunTicks(15);
        await SendBui(GpsUiKey.Key, new GpsSetEnabledMessage(true), sender);
        await SendBui(GpsUiKey.Key, new GpsSetTrackedEntityMessage(partnerGps), sender);
        await SendBui(GpsUiKey.Key, new GpsPartnerSosMessage(), sender);
        var cooldown = SEntMan.GetComponent<GpsPartnerCooldownComponent>(ToServer(sender));
        var next = cooldown.NextManual;
        Assert.That(next, Is.GreaterThan(Server.Timing.CurTime));
        await SendBui(GpsUiKey.Key, new GpsPartnerSosMessage(), sender);
        Assert.That(cooldown.NextManual, Is.EqualTo(next));
        Assert.That(SEntMan.GetComponent<GPSComponent>(ToServer(sender)).InDistress, Is.False);
    }
}
