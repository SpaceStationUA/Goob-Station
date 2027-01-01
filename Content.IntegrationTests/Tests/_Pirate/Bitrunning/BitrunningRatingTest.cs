// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Interaction;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class BitrunningRatingTest
{
    [TestCase(60, 0, 11, "A")]
    [TestCase(61, 0, 6, "C")]
    [TestCase(120, 1, 11, "A")]
    [TestCase(121, 2, 14, "S")]
    [TestCase(300, 1, 9, "B")]
    [TestCase(301, 0, 3, "D")]
    [TestCase(600, 1, 8, "B")]
    [TestCase(601, 1, 7, "C")]
    public void TimeAndThreatsAffectScore(int seconds, int threats, int score, string grade)
    {
        var domain = PirateQuantumConsoleDomainState.Domains.Single(d => d.Id == "gondola_asteroid");
        var actual = PirateBitrunningSystem.Score(domain, TimeSpan.FromSeconds(seconds), threats);
        Assert.That(actual, Is.EqualTo(score));
        Assert.That(PirateBitrunningSystem.Grade(actual), Is.EqualTo(grade));
    }

    [Test]
    public async Task ServerUpgradesHaveLimits()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var machine = em.SpawnAttachedTo("PirateQuantumServer", map.GridCoords);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var parts = em.GetComponent<PirateQuantumServerComponent>(machine);
            EntityUid Install(string id)
            {
                var item = em.SpawnAttachedTo(id, map.GridCoords);
                var ev = new InteractUsingEvent(user, item, machine, map.GridCoords);
                em.EventBus.RaiseLocalEvent(machine, ev);
                Assert.That(ev.Handled, Is.True);
                return item;
            }

            var domain = PirateQuantumConsoleDomainState.Domains.Single(d => d.Id == "colossus");
            Assert.That(domain.CanViewReward(parts.Scanner, 3), Is.False);
            Assert.That(domain.CanLoad(2), Is.False);
            Assert.That(domain.CanLoad(3), Is.True);
            Assert.That(PirateBitrunningSystem.Cooldown(parts.Capacitor).TotalSeconds, Is.EqualTo(120));
            for (var i = 0; i < 3; i++)
            {
                Install("AnomalyScanner");
                Install("PartCapacitor");
                Install("MicroManipulatorStockPart");
            }

            Assert.That(parts.Servos, Is.EqualTo(5));
            Assert.That(domain.CanViewReward(parts.Scanner, 3), Is.True);
            Assert.That(em.IsQueuedForDeletion(Install("PartCapacitor")), Is.False);
            Assert.That(parts.Capacitor, Is.EqualTo(4));
            Assert.That(PirateBitrunningSystem.Cooldown(parts.Capacitor).TotalSeconds, Is.EqualTo(66));
        });
        await pair.CleanReturnAsync();
    }
}
