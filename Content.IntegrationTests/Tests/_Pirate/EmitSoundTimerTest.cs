// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Sound;
using Content.Shared.Sound.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class EmitSoundTimerTest
{
    [Test]
    public async Task DueSoundWaitsForAnEnabledAndUnpausedEmitter()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var metadata = server.System<MetaDataSystem>();
            var system = server.System<EmitSoundSystem>();
            var uid = server.EntMan.SpawnAttachedTo("MobAnnoyingDuckBot", map.GridCoords);
            var emitter = server.EntMan.GetComponent<SpamEmitSoundComponent>(uid);
            var now = server.Timing.CurTime;

            system.SetEnabled((uid, emitter), false);
            emitter.NextSound = now;
            system.Update(0f);
            Assert.That(emitter.NextSound, Is.EqualTo(now));

            system.SetEnabled((uid, emitter), true);
            emitter.NextSound = now;
            metadata.SetEntityPaused(uid, true);
            system.Update(0f);
            Assert.That(emitter.NextSound, Is.EqualTo(now));

            metadata.SetEntityPaused(uid, false);
            system.Update(0f);
            Assert.That(emitter.NextSound - now, Is.InRange(emitter.MinInterval, emitter.MaxInterval));
        });
        await pair.CleanReturnAsync();
    }
}
