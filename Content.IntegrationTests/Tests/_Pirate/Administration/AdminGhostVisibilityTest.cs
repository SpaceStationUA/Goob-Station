// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Managers;
using Content.Shared._Pirate.Administration.Ghost;
using Content.Shared.Eye;
using Content.Shared.Follower;
using Content.Shared.Follower.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

[TestFixture]
public sealed class AdminGhostVisibilityTest
{
    [Test]
    public async Task HiddenObserverSeesInventoryAndNewPickups()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var session = pair.Player!;
        EntityUid admin = default, item = default;
        await server.WaitAssertion(() =>
        {
            admin = em.SpawnAttachedTo("AdminObserver", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(session.UserId, session.Name);
            minds.TransferTo(mind, admin);
            Assert.That(em.GetComponent<EyeComponent>(admin).VisibilityMask & (int) VisibilityFlags.Admin, Is.Not.Zero);
        });
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            Toggle(em, admin);
            server.System<SharedEyeSystem>().RefreshVisibilityMask(admin);
            item = em.SpawnAttachedTo("Screwdriver", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(admin, item), Is.True);
            var required = em.GetComponent<MetaDataComponent>(item).VisibilityMask;
            Assert.That(required & (int) VisibilityFlags.Admin, Is.Not.Zero);
            Assert.That(em.GetComponent<EyeComponent>(admin).VisibilityMask & required, Is.EqualTo(required));
        });
        await pair.RunTicksSync(10);
        await client.WaitAssertion(() =>
        {
            var observer = pair.ToClientUid(admin);
            Assert.That(client.System<InventorySystem>().TryGetSlotEntity(observer, "back", out _), Is.True);
            Assert.That(client.System<SharedHandsSystem>().IsHolding(observer, pair.ToClientUid(item)), Is.True);
        });
        await server.WaitAssertion(() =>
        {
            server.ResolveDependency<IAdminManager>().DeAdmin(session);
            Assert.That(em.GetComponent<AdminGhostComponent>(admin).Hidden, Is.False);
            Assert.That(em.GetComponent<EyeComponent>(admin).VisibilityMask & (int) VisibilityFlags.Admin, Is.Zero);
            Assert.That(em.GetComponent<MetaDataComponent>(item).VisibilityMask & (int) VisibilityFlags.Admin, Is.Zero);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HidingStopsOrbitAndRejectsStaleFollowRequests()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var session = pair.Player!;
            var admin = em.SpawnAttachedTo("AdminObserver", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(session.UserId, session.Name);
            minds.TransferTo(mind, admin);
            var ghost = em.SpawnAttachedTo("MobObserver", map.GridCoords);
            var other = em.SpawnAttachedTo("MobObserver", map.GridCoords);
            var followers = server.System<FollowerSystem>();
            followers.StartFollowingEntity(ghost, admin);
            Assert.That(em.GetComponent<TransformComponent>(ghost).ParentUid, Is.EqualTo(admin));

            Toggle(em, admin);
            Assert.That(em.HasComponent<FollowerComponent>(ghost), Is.False);
            Assert.That(em.HasComponent<OrbitVisualsComponent>(ghost), Is.False);
            Assert.That(em.GetComponent<TransformComponent>(ghost).ParentUid, Is.Not.EqualTo(admin));
            Assert.That(followers.CanGhostFollow(ghost, admin), Is.False);
            Assert.That(em.GetComponent<EyeComponent>(ghost).VisibilityMask & (int) VisibilityFlags.Admin, Is.Zero);

            followers.StartFollowingEntity(ghost, other);
            followers.StartFollowingEntity(ghost, admin);
            Assert.That(em.GetComponent<FollowerComponent>(ghost).Following, Is.EqualTo(other));
            Toggle(em, admin);
            followers.StartFollowingEntity(ghost, admin);
            Assert.That(em.GetComponent<FollowerComponent>(ghost).Following, Is.EqualTo(admin));
        });
        await pair.CleanReturnAsync();
    }

    private static void Toggle(IEntityManager em, EntityUid admin)
    {
        var toggle = new ToggleAGhostHideEvent { Performer = admin };
        em.EventBus.RaiseLocalEvent(admin, toggle);
        Assert.That(toggle.Handled, Is.True);
    }
}
