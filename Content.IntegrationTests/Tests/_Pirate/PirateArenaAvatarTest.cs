// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.ArenaConsole;
using Content.Server.Body.Systems;
using Content.Server.Mind;
using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Body.Part;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class PirateArenaAvatarTest
{
    [TestCase(false)]
    [TestCase(true)]
    public async Task LosingHordeAvatarReturnsPlayerToOriginalBody(bool gib)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var player = pair.Player!;
        var em = server.EntMan;
        var bodies = server.System<BodySystem>();
        var minds = server.System<MindSystem>();
        EntityUid user = default;

        await server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            var avatar = em.SpawnEntity("ADTArenaHordeSurvivor", map.GridCoords);
            var mind = minds.CreateMind(player.UserId, player.Name);
            minds.TransferTo(mind, user);
            em.EnsureComponent<ADTArenaPlayerComponent>(user).Avatar = avatar;
            em.EnsureComponent<ADTArenaAvatarComponent>(avatar).Player = user;
            minds.Visit(mind, avatar);
            Assert.That(player.AttachedEntity, Is.EqualTo(avatar));

            if (gib)
                bodies.GibBody(avatar, gibOrgans: true);
            else
            {
                var head = bodies.GetBodyChildrenOfType(avatar, BodyPartType.Head).Single().Id;
                Assert.That(bodies.TryDetachPart(head), Is.True);
            }

            Assert.That(mind.Comp.OwnedEntity, Is.EqualTo(user));
            Assert.That(mind.Comp.VisitingEntity, Is.Null);
        });

        await pair.RunTicksSync(2);
        await server.WaitAssertion(() => Assert.That(player.AttachedEntity, Is.EqualTo(user)));
        await pair.CleanReturnAsync();
    }
}
