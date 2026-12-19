// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server.Station.Systems;
using Content.Server._Pirate.Cargo;
using Content.Server._Pirate.Cargo.TamperSeal;
using Content.Server.Cargo.Systems;
using Content.Shared._Pirate.Cargo.TamperSeal;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.Station.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Cargo;

[TestFixture]
public sealed class CargoSealTest
{
    [TestCase(false, 10)]
    [TestCase(true, 0)]
    public async Task OnlyAnAuthorizedCourierDeliveryPaysAndOnlyOnce(bool onShuttle, int expected)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var cargo = server.System<CargoSystem>();
        var access = server.System<SharedAccessSystem>();
        EntityUid user = default;
        EntityUid station = default;
        EntityUid crate = default;
        var balance = 0;

        void TryUnseal()
        {
            var attempt = new StorageOpenAttemptEvent(user, false);
            em.EventBus.RaiseLocalEvent(crate, ref attempt);
            Assert.That(attempt.Cancelled, Is.True);
        }

        await server.WaitAssertion(() =>
        {
            // Keep the courier and three crates on separate tiles throughout the do-after.
            var tiles = server.System<SharedMapSystem>();
            for (var x = 1; x < 4; x++)
                tiles.SetTile(map.Grid.Owner, map.Grid.Comp, map.GridCoords.Offset(new Vector2(x, 0)), map.Tile.Tile);

            station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationDataComponent>(station);
            server.System<StationSystem>().AddGridToStation(station, map.Grid.Owner);
            if (onShuttle)
                em.EnsureComponent<CargoShuttleComponent>(map.Grid.Owner);
            var bank = em.EnsureComponent<StationBankAccountComponent>(station);
            balance = cargo.GetBalanceFromAccount((station, bank), "Cargo");
            user = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(3.5f, 0.5f)));
            em.EnsureComponent<AccessComponent>(user);
            var slot = 0;
            EntityUid Deliver(string account, bool courier)
            {
                var product = em.SpawnAttachedTo("CrateGenericSteel", map.GridCoords.Offset(new Vector2(0.5f + slot++, 0.5f)));
                var order = new CargoOrderData(1, "CrateGenericSteel", "crate", 105, 1, "User", "", account, 0);
                var delivery = new CargoDeliveryEvent(station, order, courier);
                em.EventBus.RaiseLocalEvent(product, ref delivery);
                return product;
            }

            Assert.That(em.HasComponent<TamperSealComponent>(Deliver("Cargo", true)), Is.False);
            var teleported = Deliver("Medical", false);
            Assert.That(em.HasComponent<TamperSealComponent>(teleported), Is.True);
            Assert.That(em.HasComponent<CargoSealSettlementComponent>(teleported), Is.False);
            crate = Deliver("Medical", true);
            TryUnseal();
        });
        await server.WaitRunTicks(60);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<StationSystem>().GetOwningStation(crate), Is.EqualTo(station));
            Assert.That(em.GetComponent<TamperSealComponent>(crate).Opened, Is.False);
            Assert.That(access.TrySetTags(user, ["Medical"]), Is.True);
            TryUnseal();
        });
        await server.WaitRunTicks(60);
        await server.WaitAssertion(() =>
        {
            Assert.That(server.System<StationSystem>().GetOwningStation(crate), Is.EqualTo(station));
            Assert.That(em.GetComponent<TamperSealComponent>(crate).Opened, Is.True);
            Assert.That(em.GetComponent<CargoSealSettlementComponent>(crate).Settled, Is.True);
            var reopen = new StorageOpenAttemptEvent(user, false);
            em.EventBus.RaiseLocalEvent(crate, ref reopen);
            Assert.That(reopen.Cancelled, Is.False);
            Assert.That(cargo.GetBalanceFromAccount(station, "Cargo"), Is.EqualTo(balance + expected));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false, 100, 100, 0)]
    [TestCase(true, 100, 40, 50)]
    [TestCase(true, 55, 45, 0)]
    [TestCase(true, 5, 5, 0)]
    public async Task BrokenSealNeverPaysTwiceOrOverdrawsCargo(bool penalties, int initial, int remaining, int refunded)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            var bank = em.EnsureComponent<StationBankAccountComponent>(station);
            var cargo = server.System<CargoSystem>();
            Assert.That(cargo.TrySetBankAccount((station, bank), "Cargo", initial), Is.True);
            var medical = cargo.GetBalanceFromAccount((station, bank), "Medical");
            if (penalties)
            {
                server.CfgMan.SetCVar(PirateVars.TamperSealPenaltyMultiplier, 0.1f);
                server.CfgMan.SetCVar(PirateVars.TamperSealRefundMultiplier, 0.5f);
            }

            var crate = em.SpawnAttachedTo("CrateGenericSteel", map.GridCoords);
            var order = new CargoOrderData(1, "CrateGenericSteel", "crate", 100, 1, "User", "", "Medical", 0);
            var delivery = new CargoDeliveryEvent(station, order, true);
            em.EventBus.RaiseLocalEvent(crate, ref delivery);
            var seal = em.GetComponent<TamperSealComponent>(crate);
            server.System<DamageableSystem>().ChangeDamage(crate,
                new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Blunt"), 100), ignoreResistances: true);
            Assert.That(seal.Destroyed, Is.True);
            var duplicate = new TamperSealDestroyedEvent(seal, null, true, true);
            em.EventBus.RaiseLocalEvent(crate, ref duplicate);
            Assert.That(cargo.GetBalanceFromAccount((station, bank), "Cargo"), Is.EqualTo(remaining));
            Assert.That(cargo.GetBalanceFromAccount((station, bank), "Medical"), Is.EqualTo(medical + refunded));
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(105, 0.1f, false, 10)]
    [TestCase(105, 0.1f, true, 11)]
    [TestCase(105, 0.5f, true, 53)]
    [TestCase(100, float.NaN, true, 0)]
    [TestCase(100, -1f, true, 0)]
    [TestCase(100, 3f, true, 100)]
    public void SingleContainerTransferIsBounded(int price, float rate, bool roundUp, int expected)
    {
        Assert.That(CargoSealSettlementSystem.Amount(price, rate, roundUp), Is.EqualTo(expected));
    }
}
