// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Globalization;
using System.Linq;
using Content.Server._Pirate.Administration.Systems;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Robust.Server.Console;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Network;
using Robust.Shared.Placement;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

public sealed class SpawnEffectTest
{
    [Test]
    public async Task OnlySuccessfulAdminPlacementsFlash()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var session = pair.Player!;
            var em = server.EntMan;
            var loc = server.ResolveDependency<ILocalizationManager>();
            var culture = loc.DefaultCulture;
            var admin = server.ResolveDependency<IAdminManager>().GetAdminData(session)!;
            var flags = admin.Flags;
            var permissions = server.ResolveDependency<IConGroupController>();
            var console = server.ResolveDependency<IServerConsoleHost>();
            const string command = "togglespawneffect";
            const string blue = "PirateAdminSpawnBluespace";
            const string red = "PirateAdminSpawnRedspace";

            int Count(string prototype) => em.EntityQuery<MetaDataComponent>()
                .Count(meta => meta.EntityPrototype?.ID == prototype);

            void Place(EntityUid item, NetUserId? user, PlacementEventAction action = PlacementEventAction.Create)
            {
                em.EventBus.RaiseEvent(EventSource.Local, new PlacementEntityEvent([new(item, map.GridCoords)], action, user));
            }

            try
            {
                loc.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                admin.Flags = AdminFlags.Admin;
                Assert.That(permissions.CanCommand(session, command), Is.False);
                admin.Flags |= AdminFlags.Spawn;
                Assert.That(permissions.CanCommand(session, command), Is.True);

                var item = em.SpawnAttachedTo("Paper", map.GridCoords);
                Place(item, session.UserId);
                Assert.That(Count(blue) + Count(red), Is.Zero);

                console.ExecuteCommand(session, command + " AdminInstantEffectBluespace");
                var removed = em.SpawnAttachedTo("Paper", map.GridCoords);
                em.QueueDeleteEntity(removed);
                Place(removed, session.UserId);
                Place(item, null);
                Place(item, new NetUserId(Guid.NewGuid()));
                Place(item, session.UserId, PlacementEventAction.Erase);
                Assert.That(Count(blue), Is.Zero);

                var second = em.SpawnAttachedTo("Paper", map.GridCoords);
                em.EventBus.RaiseEvent(EventSource.Local, new PlacementEntityEvent(
                    [new(removed, map.GridCoords), new(item, map.GridCoords), new(second, map.GridCoords)],
                    PlacementEventAction.Create,
                    session.UserId));
                Assert.That(Count(blue), Is.EqualTo(1));
                Place(item, session.UserId);
                Assert.That(Count(blue), Is.EqualTo(1));

                console.ExecuteCommand(session, command);
                // TestingServerConsoleHost treats every WriteError as a failed assertion.
                var effects = server.System<SpawnEffectSystem>();
                Assert.That(effects.TrySetEffect(session.UserId, "AdminInstantEffectEMP"), Is.False);
                Place(item, session.UserId);
                Assert.That(Count("AdminInstantEffectEMP"), Is.Zero);
                Assert.That(Count(blue), Is.EqualTo(1));

                console.ExecuteCommand(session, command + " AdminInstantEffectRedspace");
                console.ExecuteCommand(session, $"spawn Paper {em.GetNetEntity(item)}");
                Assert.That(Count(red), Is.EqualTo(1));
            }
            finally
            {
                admin.Flags = flags;
                loc.SetCulture(culture!);
            }
        });
        await pair.CleanReturnAsync();
    }
}
