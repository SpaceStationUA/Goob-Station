// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Actions;
using Content.Shared.Actions.Components;
using Content.Shared.Hands.EntitySystems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class PirateBitrunningSpellTest
{
    [Test]
    public async Task CantripsAndDeathLoopAreBoundToAvatars()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var actions = server.System<SharedActionsSystem>();
        var hands = server.System<SharedHandsSystem>();

        await server.WaitAssertion(() =>
        {
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            em.EnsureComponent<PirateBitrunningAvatarComponent>(avatar);

            void Cast(EntityUid caster, string prototype)
            {
                var action = actions.AddAction(caster, prototype);
                Assert.That(action, Is.Not.Null, prototype);
                actions.PerformAction(caster, (action!.Value, em.GetComponent<ActionComponent>(action.Value)), predicted: false);
            }

            Cast(user, "ActionPirateBitrunnerDeathLoop");
            Assert.That(em.HasComponent<PirateBitrunningDeathLoopComponent>(user), Is.False);
            Cast(avatar, "ActionPirateBitrunnerDeathLoop");
            Assert.That(em.HasComponent<PirateBitrunningDeathLoopComponent>(avatar), Is.True);

            Cast(avatar, "ActionPirateBitrunnerProduceWater");
            Cast(avatar, "ActionPirateBitrunnerProduceFlame");
            var held = hands.EnumerateHeld(avatar).Select(uid => em.GetComponent<MetaDataComponent>(uid).EntityPrototype?.ID);
            Assert.That(held, Is.EquivalentTo(new[] { "PirateBitrunningWaterGlass", "PirateBitrunningColdFire" }));
        });
        await pair.CleanReturnAsync();
    }
}
