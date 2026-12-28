// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Contamination;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class DisposableGlovesTest
{
    [TestCase(true, false, true)]
    [TestCase(true, true, false)]
    [TestCase(false, false, false)]
    public async Task EquippingGlovesChecksHandsAndHeldItems(bool washed, bool holdingWrench, bool sterile)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var hands = server.System<SharedHandsSystem>();
            var contamination = server.System<ContaminationSystem>();
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var gloves = em.SpawnAttachedTo("ClothingHandsGlovesLatex", map.GridCoords);

            if (washed)
                contamination.WashHands(user, 1f);
            if (holdingWrench)
                Assert.That(hands.TryPickupAnyHand(user, em.SpawnAttachedTo("Wrench", map.GridCoords)), Is.True);

            Assert.That(hands.TryPickupAnyHand(user, gloves), Is.True);
            Assert.That(contamination.IsSterile(gloves), Is.True);
            Assert.That(server.System<InventorySystem>().TryEquip(user, gloves, "gloves", triggerHandContact: true), Is.True);
            Assert.That(contamination.IsSterile(gloves), Is.EqualTo(sterile));
        });
        await pair.CleanReturnAsync();
    }
}
