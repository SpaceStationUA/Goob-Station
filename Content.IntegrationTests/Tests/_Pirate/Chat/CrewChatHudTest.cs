// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Server.Chat.Systems;
using Content.Server.Speech;
using Content.Shared.Chat;
using Content.Shared.IdentityManagement;
using Content.Shared.Mind;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Chat;

[TestFixture]
public sealed class CrewChatHudTest
{
    [Test]
    public async Task TargetedGesturesUseApparentIdentityAndAnnouncementsKeepChatDelivery()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        EntityUid player = default;
        EntityUid target = default;
        NetEntity netTarget = default;
        const string alias = "Видимийматрос";
        const string announcement = "Оголошеннядляекіпажу";

        await server.WaitAssertion(() =>
        {
            player = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(pair.Player!.UserId), player);
            target = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            netTarget = entities.GetNetEntity(target);
        });
        await pair.RunTicksSync(10);

        await server.WaitAssertion(() =>
        {
            var menu = server.System<EmotesMenuSystem>();
            var far = entities.SpawnAttachedTo("Pen", new EntityCoordinates(map.Grid.Owner, 100f, 0f));
            Assert.That(menu.CanTarget(player, far), Is.False);
            Assert.That(menu.CanTarget(player, target), Is.True);

            var identity = Identity.Entity(target, entities);
            Assert.That(identity, Is.Not.EqualTo(target));
            server.System<MetaDataSystem>().SetEntityName(identity, alias);

            var chat = server.System<ChatSystem>();
            Assert.That(chat.TryEmoteWithChat(player, "WaveTargeted"), Is.False);
            chat.DispatchGlobalAnnouncement(announcement, playSound: false);
        });

        await client.WaitPost(() => client.EntMan.RaisePredictiveEvent(new PlayEmoteMessage("WaveTargeted", netTarget)));
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            var history = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>().History;
            Assert.That(history.Any(entry => entry.Msg.Channel == ChatChannel.Emotes &&
                !entry.Msg.IsAnnouncement && entry.Msg.Message.Contains(alias)), Is.True);
            Assert.That(history.Count(entry => entry.Msg.Channel == ChatChannel.Radio &&
                entry.Msg.IsAnnouncement && entry.Msg.Message == announcement), Is.EqualTo(1));
        });
        await pair.CleanReturnAsync();
    }
}
