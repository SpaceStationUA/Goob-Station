// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Administration.DamageAlerts;
using Content.Shared.Damage;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

[TestFixture]
public sealed class AdminDamageAlertTest
{
    [Test]
    public async Task MarkerReplacesItselfAndThrottlesDamageAlerts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        EntityUid marker = default;
        await server.WaitPost(() =>
        {
            marker = entities.SpawnAttachedTo("ReinforcedWindowHoneypot", map.GridCoords);
        });

        await pair.RunSeconds(0.2f);

        EntityUid window = default;
        TimeSpan next = default;
        void Hit()
        {
            var damage = new DamageSpecifier(server.ProtoMan.Index<DamageTypePrototype>("Blunt"), FixedPoint2.New(1));
            server.System<DamageableSystem>().TryChangeDamage(window, damage, ignoreResistances: true);
        }

        await server.WaitAssertion(() =>
        {
            Assert.That(entities.EntityExists(marker), Is.False);
            var (watch, meta) = entities.EntityQuery<AdminNotifyOnDamageComponent, MetaDataComponent>(true)
                .Single(pair => pair.Item2.EntityPrototype?.ID == "ReinforcedWindow");
            window = meta.Owner;
            Assert.That(watch.NextAlert, Is.EqualTo(TimeSpan.Zero));
            Hit();
            next = watch.NextAlert;
            Assert.That(next, Is.GreaterThan(TimeSpan.Zero));
        });

        await pair.RunSeconds(0.2f);
        await server.WaitAssertion(() =>
        {
            Hit();
            Assert.That(entities.GetComponent<AdminNotifyOnDamageComponent>(window).NextAlert, Is.EqualTo(next));
        });
        await pair.CleanReturnAsync();
    }
}
