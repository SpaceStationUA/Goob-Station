// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.Stains;
using Robust.Client.GameObjects;
using Robust.Client.Timing;
using Robust.Shared.GameObjects;
using Robust.Shared.GameStates;
using Robust.Shared.Maths;
using Robust.Shared.Utility;
using StainState = Content.Goobstation.Shared.Stains.StainableComponent.StainableComponent_AutoState;

namespace Content.IntegrationTests.Tests._Pirate.Stains;

[TestFixture]
public sealed class EquipmentStainVisualsTest
{
    [Test]
    public async Task EmptySlotDoesNotReuseRemovedVestState()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true });
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var em = client.EntMan;
            // MapInit would equip Laika's starting vest in addition to the layer under test.
            var dog = em.Spawn("MobSecDogLaika", doMapInit: false);
            var sprite = em.GetComponent<SpriteComponent>(dog);
            var sprites = client.System<SpriteSystem>();
            var stain = em.EnsureComponent<StainableComponent>(dog);

            void Refresh()
            {
                using var guard = client.ResolveDependency<IClientGameTiming>().StartStateApplicationArea();
                var state = new StainState { Color = Color.FromHex("#800000"), Intensity = 0.015f };
                var message = new ComponentHandleState(state, null);
                em.EventBus.RaiseComponentEvent(dog, stain, ref message);
            }

            // Removing the vest shifts the empty eyes slot into its place in the stain pass.
            Assert.That(sprites.LayerMapTryGet((dog, sprite), "eyes", out var eyes, false), Is.True);
            const string vestState = "equipped-OUTERCLOTHING-secdog";
            var vest = sprites.AddRsiLayer((dog, sprite), vestState,
                new ResPath("_Pirate/Clothing/OuterClothing/Armor/duravest.rsi"), eyes);
            var visibleStains = sprite.AllLayers.OfType<SpriteComponent.Layer>()
                .Where(layer => layer.Visible && layer.ShaderPrototype?.Id == "Stain");
            Refresh();
            Assert.That(visibleStains.Any(layer => layer.State.Name == vestState), Is.True);

            Assert.That(sprites.RemoveLayer((dog, sprite), vest), Is.True);
            Refresh();
            Assert.That(visibleStains.Any(layer => layer.State.Name == vestState), Is.False);
            Assert.That(visibleStains.Any(layer => layer.State.Name == "base"), Is.True);
            foreach (var layer in visibleStains)
            {
                Assert.That(layer.ActualRsi!.TryGetState(layer.State, out _), Is.True,
                    $"Stain layer would display the animated error sprite for '{layer.State}'.");
            }

            em.DeleteEntity(dog);
        });
        await pair.CleanReturnAsync();
    }
}
