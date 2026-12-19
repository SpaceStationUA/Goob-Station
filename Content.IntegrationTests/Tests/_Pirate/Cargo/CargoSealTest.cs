// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Cargo;
using Content.Server._Pirate.Cargo.TamperSeal;
using Content.Server.Cargo.Systems;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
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
    [Test]
    public async Task OnlyAnAuthorizedCourierDeliveryPaysAndOnlyOnce()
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
            station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            var bank = em.EnsureComponent<StationBankAccountComponent>(station);
            balance = cargo.GetBalanceFromAccount((station, bank), "Cargo");
            user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.EnsureComponent<AccessComponent>(user);
            EntityUid Deliver(string account, bool courier)
            {
                var product = em.SpawnAttachedTo("CrateGenericSteel", map.GridCoords);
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
            Assert.That(em.GetComponent<TamperSealComponent>(crate).Opened, Is.False);
            Assert.That(access.TrySetTags(user, ["Medical"]), Is.True);
            TryUnseal();
        });
        await server.WaitRunTicks(60);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<TamperSealComponent>(crate).Opened, Is.True);
            var reopen = new StorageOpenAttemptEvent(user, false);
            em.EventBus.RaiseLocalEvent(crate, ref reopen);
            Assert.That(reopen.Cancelled, Is.False);
            Assert.That(cargo.GetBalanceFromAccount(station, "Cargo"), Is.EqualTo(balance + 10));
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
