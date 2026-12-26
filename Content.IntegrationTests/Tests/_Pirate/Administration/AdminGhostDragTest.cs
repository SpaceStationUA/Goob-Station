// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Controls;
using Content.Server.Administration.Managers;
using Content.Shared.DragDrop;
using Content.Shared.Mind;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.GameObjects;
using Robust.Shared.Input;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

[TestFixture]
public sealed class AdminGhostDragTest
{
    public enum Outcome { Transfer, Return, Cancel, Occupied, DeAdmin }

    [TestCase(Outcome.Transfer)]
    [TestCase(Outcome.Return)]
    [TestCase(Outcome.Cancel)]
    [TestCase(Outcome.Occupied)]
    [TestCase(Outcome.DeAdmin)]
    public async Task GhostDropRequiresConfirmationAndRechecksAccess(Outcome outcome)
    {
        // Let the dummy session enter the lobby before attaching a mind to it.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var player = await server.AddDummySession("Observer");
        await pair.RunTicksSync(5);
        var admin = pair.Player!;
        var em = server.EntMan;
        var minds = server.System<SharedMindSystem>();
        EntityUid user = default, ghost = default, body = default, mind = default;

        await server.WaitAssertion(() =>
        {
            user = em.SpawnAttachedTo("AdminObserver", map.GridCoords);
            minds.TransferTo(minds.CreateMind(admin.UserId, admin.Name), user);
            ghost = em.SpawnAttachedTo("MobObserver", map.GridCoords);
            body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            mind = minds.CreateMind(player.UserId, player.Name);
            if (outcome == Outcome.Return)
            {
                minds.TransferTo(mind, body);
                minds.Visit(mind, ghost);
            }
            else
                minds.TransferTo(mind, ghost);
        });
        await pair.RunTicksSync(10);

        await client.WaitAssertion(() =>
        {
            var source = pair.ToClientUid(ghost);
            var target = pair.ToClientUid(body);
            var drag = new CanDragEvent();
            client.EntMan.EventBus.RaiseLocalEvent(source, ref drag);
            Assert.That(drag.Handled, Is.True);
            var drop = new CanDropDraggedEvent(pair.ToClientUid(user), target);
            client.EntMan.EventBus.RaiseLocalEvent(source, ref drop);
            Assert.That(drop.CanDrop, Is.True);
            client.EntMan.RaisePredictiveEvent(new DragDropRequestEvent(
                client.EntMan.GetNetEntity(source), client.EntMan.GetNetEntity(target)));
        });
        await pair.RunTicksSync(10);

        EntityUid? occupant = null;
        await server.WaitAssertion(() =>
        {
            Assert.That(player.AttachedEntity, Is.EqualTo(ghost));
            if (outcome == Outcome.Occupied)
            {
                occupant = minds.CreateMind(null).Owner;
                minds.TransferTo(occupant.Value, body);
            }
            if (outcome == Outcome.DeAdmin)
                server.ResolveDependency<IAdminManager>().DeAdmin(admin);
        });

        Button button = default!;
        await client.WaitAssertion(() =>
        {
            var ui = client.ResolveDependency<IUserInterfaceManager>();
            var window = ui.WindowRoot.Children.OfType<DialogWindow>().Single();
            button = window.FindControl<Button>(outcome == Outcome.Cancel ? "CancelButton" : "OkButton");
            button.Mode = BaseButton.ActionMode.Press;
            button.MuteSounds = true;
        });
        var screen = new ScreenCoordinates(Vector2.Zero, default);
        foreach (var state in new[] { BoundKeyState.Down, BoundKeyState.Up })
            await client.DoGuiEvent(button, new GUIBoundKeyEventArgs(EngineKeyFunctions.UIClick, state, screen, false, Vector2.Zero, Vector2.Zero));
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var transferred = outcome is Outcome.Transfer or Outcome.Return;
            Assert.That(player.AttachedEntity, Is.EqualTo(transferred ? body : ghost));
            Assert.That(admin.AttachedEntity, Is.EqualTo(user));
            Assert.That(minds.GetMind(body), Is.EqualTo(transferred ? mind : occupant));
        });
        await pair.CleanReturnAsync();
    }
}
