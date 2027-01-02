// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Server.Xenoarchaeology.Artifact.XAT;
using Content.Server.Xenoarchaeology.Artifact.XAT.Components;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Xenoarchaeology.Artifact;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ArtifactMagnetTest
{
    [Test]
    public async Task MagnetRequiresActiveBootsInRangeAfterChangingPairs()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;

        await server.WaitAssertion(() =>
        {
            var artifacts = server.System<SharedXenoArtifactSystem>();
            var magnets = server.System<XATMagnetSystem>();
            var toggle = server.System<ItemToggleSystem>();
            var artifact = em.SpawnAttachedTo("TestArtifact", map.GridCoords);
            Assert.That(artifacts.AddNode(artifact, "TestArtifactNode", out var node), Is.True);
            em.EnsureComponent<XATMagnetComponent>(node!.Value.Owner);

            void Check(bool expected)
            {
                magnets.Update(0f);
                Assert.That(em.HasComponent<XenoArtifactUnlockingComponent>(artifact), Is.EqualTo(expected));
            }

            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var nearby = em.SpawnAttachedTo("ClothingShoesBootsMag", map.GridCoords);
            Check(false);

            var far = em.SpawnAttachedTo("ClothingShoesBootsMag", map.GridCoords.Offset(new Vector2(10, 0)));
            Assert.That(toggle.TryActivate(far, user), Is.True);
            Check(false);
            Assert.That(toggle.TryDeactivate(far, user), Is.True);
            Check(false);
            Assert.That(toggle.TryActivate(far, user), Is.True);
            Check(false);

            em.DeleteEntity(far);
            Assert.That(toggle.TryActivate(nearby, user), Is.True);
            Check(true);
        });
        await pair.CleanReturnAsync();
    }
}
