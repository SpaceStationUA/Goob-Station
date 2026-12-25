// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using Content.Server._Pirate.CartridgeLoader;
using Content.Server.CartridgeLoader;
using Content.Shared._Pirate.CartridgeLoader;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.CartridgeLoader;
using Content.Shared.PDA;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Network;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PublicJobsTest
{
    [Test]
    public async Task JobBoardNeverDisplacesOtherPreinstalledPrograms()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var loader = server.System<CartridgeLoaderSystem>();
            foreach (var id in new[] { "HoSPDA", "DetectivePDA", "BrigmedicPDA", "CentcomPDA", "AdminPDA", "NavyCaptainPDA", "ERTLeaderPDA" })
            {
                var pda = server.EntMan.SpawnAttachedTo(id, map.GridCoords);
                var programs = server.EntMan.GetComponent<CartridgeLoaderComponent>(pda);
                Assert.That(programs.DiskSpace, Is.GreaterThanOrEqualTo(programs.PreinstalledPrograms.Count), id);
                Assert.That(loader.GetInstalled(pda).Count, Is.EqualTo(programs.PreinstalledPrograms.Count), id);
                Assert.That(loader.TryGetProgram<BountyContractsCartridgeComponent>(pda, out _), Is.True, id);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PublicBoardUsesActivePdaAndValidatesPostsAndDeletion()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            var board = em.EnsureComponent<PublicJobsComponent>(station);
            var actor = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, actor);
            var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
            var loader = server.System<CartridgeLoaderSystem>();
            Assert.That(loader.TryGetProgram<BountyContractsCartridgeComponent>(pda, out var program), Is.True);
            var ui = server.System<SharedUserInterfaceSystem>();
            ui.OpenUi(pda, PdaUiKey.Key, actor);

            void Send(PublicJobsMessage message)
                => em.EventBus.RaiseLocalEvent(pda, new CartridgeUiMessage(message) { Actor = actor, UiKey = PdaUiKey.Key });
            void Publish(string title = "Кур’єр", int reward = 300, PublicJobCategory category = PublicJobCategory.Service)
                => Send(new(PublicJobsAction.Publish, category: category, title: title, description: "Зайдіть у бар", reward: reward));

            Publish();
            Assert.That(board.Jobs, Is.Empty);
            loader.ActivateProgram(pda, program!.Value);
            Publish(" ");
            Publish(new string('x', 33));
            Publish(category: (PublicJobCategory) 255);
            Publish(reward: -1);
            Publish(reward: int.MaxValue);
            Assert.That(board.Jobs, Is.Empty);
            Publish();
            Publish("Кухар");
            Assert.That(board.Jobs, Has.Count.EqualTo(1));
            Assert.That(ui.TryGetUiState<PublicJobsUiState>(pda, PdaUiKey.Key, out var state), Is.True);
            var post = state!.Jobs[0];
            Assert.That(post.Reward, Is.EqualTo(300));
            Assert.That(post.Title, Is.EqualTo("Кур’єр"));
            Assert.That(state.Removable, Does.Contain(post.Id));
            Send(new(PublicJobsAction.Remove, Guid.Empty));
            Assert.That(board.Jobs, Has.Count.EqualTo(1));
            Send(new(PublicJobsAction.Remove, post.Id));
            Assert.That(board.Jobs, Is.Empty);
            Assert.That(state.Jobs, Has.Count.EqualTo(1), "An old snapshot must not mutate");

            board.Jobs.Add((post, new NetUserId(Guid.NewGuid())));
            Send(new(PublicJobsAction.Remove, post.Id));
            Assert.That(board.Jobs, Has.Count.EqualTo(1));
            em.EnsureComponent<AccessComponent>(actor);
            Assert.That(server.System<SharedAccessSystem>().TrySetTags(actor, ["HeadOfPersonnel"]), Is.True);
            Send(new(PublicJobsAction.Remove, post.Id));
            Assert.That(board.Jobs, Is.Empty);
        });
        await pair.CleanReturnAsync();
    }
}
