// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Server._Pirate.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Store.Systems;
using Content.Shared._Funkystation.Clothing.Components;
using Content.Shared.Atmos.Components;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo.Events;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Flash.Components;
using Content.Shared.IdentityManagement.Components;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Stacks;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Forum;

[TestFixture]
public sealed class ForumFixesTest
{
    [TestCase("ClothingMaskWeldingGas", false)]
    [TestCase("ClothingEyesGlassesWelding", true)]
    public async Task WeldingVisorOnlyTogglesEyeProtection(string prototype, bool startsLowered)
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var visor = em.SpawnAttachedTo(prototype, map.GridCoords);
            var toggle = pair.Server.System<ItemToggleSystem>();
            CheckVisor(startsLowered);
            Assert.That(toggle.Toggle(visor), Is.True);
            CheckVisor(!startsLowered);
            Assert.That(toggle.Toggle(visor), Is.True);
            CheckVisor(startsLowered);

            void CheckVisor(bool lowered)
            {
                Assert.That(em.HasComponent<EyeProtectionComponent>(visor), Is.EqualTo(lowered));
                Assert.That(em.HasComponent<FlashImmunityComponent>(visor), Is.EqualTo(lowered));
                Assert.That(em.HasComponent<WeldingMaskOverlayComponent>(visor), Is.EqualTo(lowered));
                if (prototype == "ClothingMaskWeldingGas")
                {
                    Assert.That(em.HasComponent<BreathToolComponent>(visor), Is.True);
                    Assert.That(em.HasComponent<IdentityBlockerComponent>(visor), Is.True);
                }
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SecLinkAcceptsUtilityTokenWithoutContainers()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var radio = em.SpawnAttachedTo("BaseSeclinkRadio", map.GridCoords);
            var token = em.SpawnAttachedTo("UtilityToken1", map.GridCoords);
            var insert = new CurrencyInsertAttemptEvent(user, radio, token, em.GetComponent<StoreComponent>(radio));
            em.EventBus.RaiseLocalEvent(radio, insert);
            Assert.That(insert.Cancelled, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyPirateGridPaysCashWithoutStationAccount()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        await pair.Server.WaitAssertion(() =>
        {
            var em = pair.Server.EntMan;
            pair.Server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var coords = map.GridCoords.Offset(new Vector2(0.5f));
            em.SpawnAttachedTo("CargoPalletSell", coords);
            var console = em.SpawnAttachedTo("ComputerPalletConsole", coords.Offset(Vector2.UnitX));
            var item = em.SpawnAttachedTo("IngotGold", coords);
            var pricing = pair.Server.System<PricingSystem>();
            var value = (int) pricing.GetPrice(item);
            Assert.That(value, Is.Positive);

            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.EntityExists(item), Is.True);

            em.EnsureComponent<PiratePalletSalesComponent>(map.Grid.Owner);
            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.EntityExists(item), Is.False);
            var cash = em.AllEntities<CashComponent>().Single().Owner;
            var stacks = pair.Server.System<SharedStackSystem>();
            Assert.That(stacks.GetCount(cash), Is.EqualTo(value));

            em.EventBus.RaiseLocalEvent(console, new CargoPalletSellMessage());
            Assert.That(em.AllEntities<CashComponent>().Single().Owner, Is.EqualTo(cash));
            Assert.That(stacks.GetCount(cash), Is.EqualTo(value));
        });
        await pair.CleanReturnAsync();
    }
}
