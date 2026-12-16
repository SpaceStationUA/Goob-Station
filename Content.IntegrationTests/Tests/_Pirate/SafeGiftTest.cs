// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Server.Achievements;
using Content.Server._Pirate.Holiday;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Holiday.Christmas;
using Content.Server.Mind;
using Content.Server.Storage.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Roles;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class SafeGiftTest
{
    [Test]
    public async Task OnlyUnwrappingTheGnomeUnlocksTheAchievement()
    {
        // A recycled pair can retain the achievement exclusions of a previous round on Empty.
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Fresh = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var session = pair.Player!;
        var achievements = server.System<AchievementSystem>();
        await PoolManager.WaitUntil(server, () => achievements.CanProgress(session));
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var player = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<MindSystem>();
            var mind = minds.CreateMind(session.UserId, session.Name);
            minds.TransferTo(mind.Owner, player, mind: mind.Comp);
            server.System<SharedRoleSystem>().MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");
            Assert.That(achievements.CanProgress(player, out _), Is.True);
            var achievement = server.ResolveDependency<IPrototypeManager>().Index<AchievementPrototype>("HowDidThatGetThere");

            foreach (var legacyId in new[] { "PresentRandomUnsafe", "PresentRandomInsane" })
            {
                var legacy = em.SpawnAttachedTo(legacyId, map.GridCoords);
                Assert.That(em.HasComponent<SafeGiftComponent>(legacy), Is.True);
                Assert.That(em.HasComponent<RandomGiftComponent>(legacy), Is.False);
            }

            void OpenGift(string reward)
            {
                var gift = em.SpawnAttachedTo("PresentRandom", map.GridCoords);
                var contents = em.GetComponent<SpawnItemsOnUseComponent>(gift);
                Assert.That(contents.Items.Any(e => e.GroupId == "GiftPool" && e.PrototypeId?.Id == reward), Is.True);
                contents.Items = contents.Items.Where(e => e.GroupId != "GiftPool" || e.PrototypeId?.Id == reward).ToList();
                Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(player, gift), Is.True);
                em.EventBus.RaiseLocalEvent(gift, new UseInHandEvent(player));
                Assert.That(em.IsQueuedForDeletion(gift), Is.True);
            }

            OpenGift("PlushieBee");
            Assert.That(achievements.IsUnlocked(session, achievement), Is.False);
            OpenGift("MobGnome");
            var gnome = em.AllComponentsList<GhostRoleComponent>()
                .Single(e => em.GetComponent<MetaDataComponent>(e.Uid).EntityPrototype?.ID == "MobGnome");
            Assert.That(em.GetComponent<TransformComponent>(gnome.Uid).ParentUid, Is.EqualTo(map.Grid.Owner));
            Assert.That(achievements.IsUnlocked(session, achievement), Is.True);
        });
        await pair.CleanReturnAsync();
    }
}
