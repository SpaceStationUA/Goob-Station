// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Server.Ghost.Roles.Components;
using Content.Server.NPC.HTN;
using Content.Server.Store.Systems;
using Content.Shared.Actions.Events;
using Content.Shared.Mind;
using Content.Shared.Prying.Components;
using Content.Shared.Roles;
using Content.Shared.Store.Components;
using Content.Shared.Weapons.Ranged.Systems;
using Content.Shared.Weapons.Reflect;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.CrewChoice;

[TestFixture]
public sealed class CryomancerTest
{
    [TestCase("MindRoleWizard", true)]
    [TestCase("MindRoleWizardDuelistRed", false)]
    [TestCase("MindRoleApprentice", false)]
    public async Task OnlyRegularWizardCanUnlockAndUseTheBundle(string role, bool allowed)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, actor, mind: mind.Comp);
            em.System<SharedRoleSystem>().MindAddRole(mind.Owner, role, silent: true);

            var book = em.SpawnAttachedTo("WizardsGrimoire", map.GridCoords);
            var stores = em.System<StoreSystem>();
            var store = em.GetComponent<StoreComponent>(book);
            stores.RefreshAllListings(store);
            var catalog = stores.GetAvailableListings(actor, book, store).ToDictionary(x => x.ID);
            Assert.That(catalog.ContainsKey("SpellbookCryomancer"), Is.EqualTo(allowed));
            Assert.That(catalog.ContainsKey("SpellbookIceSculpture"), Is.False);
            var bundle = store.FullListingsCatalog.Single(x => x.ID == "SpellbookCryomancer");
            Assert.That(bundle.Cost["WizCoin"], Is.EqualTo(store.Balance["WizCoin"]));

            // Simulate an already purchased grimoire changing hands.
            bundle.PurchaseAmount++;
            catalog = stores.GetAvailableListings(actor, book, store).ToDictionary(x => x.ID);
            Assert.That(catalog.ContainsKey("SpellbookCryomancer"), Is.False);
            foreach (var id in new[] { "SpellbookFrozenTome", "SpellbookFreezeRune", "SpellbookIceSculpture" })
            {
                Assert.That(catalog.ContainsKey(id), Is.EqualTo(allowed), id);
                if (allowed)
                    Assert.That(catalog[id].Cost["WizCoin"].Float(), Is.Zero, id);
            }

            var action = em.Spawn("ActionRuneSummonIce", MapCoordinates.Nullspace);
            var cast = new ActionAttemptEvent(actor);
            em.EventBus.RaiseLocalEvent(action, ref cast);
            Assert.That(cast.Cancelled, Is.EqualTo(!allowed));
            var tome = em.SpawnAttachedTo("WeaponFrozentome", map.GridCoords);
            var shoot = new AttemptShootEvent(actor, null);
            em.EventBus.RaiseLocalEvent(tome, ref shoot);
            Assert.That(shoot.Cancelled, Is.EqualTo(!allowed));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RuneSpawnsOneControllableGuardianAfterTwoSeconds()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var rune = EntityUid.Invalid;
        List<EntityUid> Guardians()
        {
            var result = new List<EntityUid>();
            var query = em.AllEntityQueryEnumerator<GhostTakeoverAvailableComponent, MetaDataComponent>();
            while (query.MoveNext(out var uid, out _, out var meta))
            {
                if (meta.EntityPrototype?.ID == "SummonIceSculpture")
                    result.Add(uid);
            }
            return result;
        }

        await server.WaitAssertion(() => rune = em.SpawnAttachedTo("RuneSummonIce", map.GridCoords));
        await pair.RunTicksSync(server.Timing.TickRate);
        await server.WaitAssertion(() => Assert.That(Guardians(), Is.Empty));
        await pair.RunTicksSync(server.Timing.TickRate * 2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(rune), Is.False);
            var guardian = Guardians().Single();
            Assert.That(em.HasComponent<HTNComponent>(guardian));
            Assert.That(em.GetComponent<PryingComponent>(guardian).PryPowered);
            Assert.That(em.GetComponent<ReflectComponent>(guardian).ReflectProb, Is.EqualTo(0.5f));
        });
        await pair.CleanReturnAsync();
    }
}
