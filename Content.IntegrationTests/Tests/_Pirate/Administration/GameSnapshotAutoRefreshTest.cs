// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using Content.IntegrationTests.Tests.Interaction;
using Content.Server._Pirate.Administration.GameSnapshot;
using Content.Server.Administration.Managers;
using Content.Server.EUI;
using Content.Shared._Pirate.Administration.GameSnapshot;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

public sealed class GameSnapshotAutoRefreshTest : InteractionTest
{
    [Test]
    public async Task AutoRefreshWaitsForIdleAndCanBeCancelled()
    {
        var locale = Client.ResolveDependency<ILocalizationManager>();
        var previousCulture = locale.DefaultCulture;
        await Client.WaitPost(() => locale.SetCulture(CultureInfo.GetCultureInfo("uk-UA")));
        try
        {
            // The first refresh closes this test view at the permission check, without capturing a frame.
            var view = new GameSnapshotEui(Server.ResolveDependency<GameSnapshotManager>(), ServerSession);
            await Server.WaitPost(() =>
            {
                Server.ResolveDependency<IAdminManager>().DeAdmin(ServerSession);
                Server.ResolveDependency<EuiManager>().OpenEui(view, ServerSession);
                view.Show(GameSnapshotStatus.Waiting);
            });
            await RunTicks(5);

            CheckBox toggle = default!;
            await Client.WaitAssertion(() =>
            {
                var text = locale.GetString("admin-spy-auto-refresh");
                toggle = GetControlFromChildren<CheckBox>(box => box.Text == text, UiMan.WindowRoot);
                Assert.That(toggle.Pressed, Is.False);
            });

            var interval = (float) MsgRequestGameSnapshot.Cooldown.TotalSeconds;
            await ClickControl(toggle);
            await RunSeconds(interval + 0.5f);
            Assert.That(view.IsShutDown, Is.False, "No requests while a frame is pending.");

            await Server.WaitPost(() => view.Show(GameSnapshotStatus.Busy));
            await RunTicks(5);
            await ClickControl(toggle);
            await RunSeconds(interval + 0.5f);
            Assert.That(view.IsShutDown, Is.False, "Unchecking cancels the scheduled retry.");

            await ClickControl(toggle);
            await RunSeconds(interval / 2);
            Assert.That(view.IsShutDown, Is.False);
            await RunSeconds(interval / 2 + 0.5f);
            Assert.That(view.IsShutDown, Is.True, "The refresh reached the server after the cooldown.");
        }
        finally
        {
            await Client.WaitPost(() => locale.SetCulture(previousCulture!));
        }
    }
}
