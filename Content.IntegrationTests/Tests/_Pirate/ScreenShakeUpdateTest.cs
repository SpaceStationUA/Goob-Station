// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._ES.Camera;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ScreenShakeUpdateTest
{
    [Test]
    public async Task OnlyExpiredEffectsOnUnpausedEyesAreRemoved()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var uid = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var metadata = server.System<MetaDataSystem>();
            var screens = server.System<ESScreenshakeSystem>();
            var effect = em.EnsureComponent<ESScreenshakeComponent>(uid);
            var now = server.Timing.CurTime;
            var expired = new ESScreenshakeCommand(null, null, now, now);
            var active = expired with { CalculatedEnd = now + TimeSpan.FromSeconds(2) };
            effect.Commands.Add(expired);
            effect.Commands.Add(expired with { Start = now - TimeSpan.FromSeconds(1) });
            effect.Commands.Add(active);

            metadata.SetEntityPaused(uid, true);
            screens.Update(0f);
            Assert.That(effect.Commands, Has.Count.EqualTo(3));

            metadata.SetEntityPaused(uid, false);
            screens.Update(0f);
            Assert.That(effect.Commands, Is.EquivalentTo(new[] { active }));

            var other = em.SpawnEntity(null, map.GridCoords);
            var noEye = em.AddComponent<ESScreenshakeComponent>(other);
            noEye.Commands.Add(expired);
            screens.Update(0f);
            Assert.That(noEye.Commands, Does.Contain(expired));
        });
        await pair.CleanReturnAsync();
    }
}
