// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.MantisBlades;
using Robust.Client.GameObjects;
using Robust.Client.Timing;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using BladeState = Content.Goobstation.Shared.MantisBlades.MantisBladeUserComponent.MantisBladeUserComponent_AutoState;

namespace Content.IntegrationTests.Tests._Pirate.Weapons;

[TestFixture]
public sealed class MantisBladeVisualsTest
{
    [Test]
    public async Task UnresolvedBladeDoesNotHideTheOtherArmOrBreakStateApplication()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var em = client.EntMan;
            var owner = em.Spawn(null, MapCoordinates.Nullspace);
            var sprite = em.EnsureComponent<SpriteComponent>(owner);
            var user = em.EnsureComponent<MantisBladeUserComponent>(owner);
            var sprites = client.System<SpriteSystem>();
            Assert.That(sprites.LayerMapTryGet((owner, sprite), BladeLayerKey.Left, out var left, false), Is.True);
            Assert.That(sprites.LayerMapTryGet((owner, sprite), BladeLayerKey.Right, out var right, false), Is.True);

            NetEntity Blade(string armPrototype)
            {
                var arm = em.Spawn(armPrototype, MapCoordinates.Nullspace);
                return em.GetNetEntity(em.SpawnAttachedTo(null, new EntityCoordinates(arm, 0, 0)));
            }

            void Apply(NetEntity first, NetEntity second)
            {
                using var guard = client.ResolveDependency<IClientGameTiming>().StartStateApplicationArea();
                var state = new BladeState { IsExtended = true, Blades = [first, second] };
                var message = new ComponentHandleState(state, null);
                em.EventBus.RaiseComponentEvent(owner, user, ref message);
            }

            var rightBlade = Blade("RightArmHuman");
            Apply(NetEntity.Invalid, rightBlade);
            Assert.That(sprite[left].Visible, Is.False);
            Assert.That(sprite[right].Visible, Is.True);

            var leftBlade = Blade("LeftArmHuman");
            Apply(leftBlade, rightBlade);
            Assert.That(sprite[left].Visible, Is.True);
            Assert.That(sprite[right].Visible, Is.True);

            Apply(NetEntity.Invalid, NetEntity.Invalid);
            Assert.That(sprite[left].Visible, Is.False);
            Assert.That(sprite[right].Visible, Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
