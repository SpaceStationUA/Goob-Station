// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Managers;
using Content.Server.Administration.UI;
using Content.Server.EUI;
using Content.Shared.Administration;
using Robust.Server.Console;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

public sealed class AnnouncementPermissionTest
{
    [Test]
    public async Task CentComCanOnlySendStationAnnouncements()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var session = pair.Player!;
            var admin = server.ResolveDependency<IAdminManager>().GetAdminData(session)!;
            var commands = server.ResolveDependency<IConGroupController>();
            var euis = server.ResolveDependency<EuiManager>();
            var original = admin.Flags;
            try
            {
                admin.Flags = AdminFlags.CentComChat;
                Assert.That(commands.CanCommand(session, "announceui"), Is.False);
                admin.Flags |= AdminFlags.Admin;
                Assert.That(commands.CanCommand(session, "announceui"), Is.True);
                Assert.That(commands.CanCommand(session, "announce"), Is.False);

                var ui = new AdminAnnounceEui();
                euis.OpenEui(ui, session);
                var message = new AdminAnnounceEuiMsg.DoAnnounce
                {
                    Announcer = "Central Command",
                    Announcement = "Test",
                    AnnounceType = AdminAnnounceType.Station,
                };
                ui.HandleMessage(message);
                Assert.That(ui.IsShutDown, Is.False);
                message.AnnounceType = AdminAnnounceType.Server;
                ui.HandleMessage(message);
                Assert.That(ui.IsShutDown, Is.True);

                admin.Flags = AdminFlags.Admin | AdminFlags.Moderator;
                Assert.That(commands.CanCommand(session, "announceui"), Is.True);
                ui = new AdminAnnounceEui();
                euis.OpenEui(ui, session);
                ui.HandleMessage(message);
                Assert.That(ui.IsShutDown, Is.False);

                admin.Flags = AdminFlags.Admin;
                Assert.That(commands.CanCommand(session, "announceui"), Is.False);
                message.AnnounceType = AdminAnnounceType.Station;
                ui.HandleMessage(message);
                Assert.That(ui.IsShutDown, Is.True);
            }
            finally
            {
                admin.Flags = original;
            }
        });
        await pair.CleanReturnAsync();
    }
}
