// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.Overlays;
using Content.Server.Shadowkin;
using Content.Shared.Shadowkin;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ShadowkinLightTest
{
    [Test]
    public async Task ExposureFollowsTheBeamAndIgnoresBlackLight()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var system = server.System<ShadowkinLightSystem>();
            var lights = server.System<SharedPointLightSystem>();
            var transform = server.System<SharedTransformSystem>();
            var mob = em.SpawnAttachedTo("MobShadowkin", map.GridCoords);
            var shadowkin = em.GetComponent<ShadowkinComponent>(mob);

            void Check(ShadowkinLightState expected)
            {
                shadowkin.NextLightUpdate = TimeSpan.MinValue;
                system.Update(0f);
                Assert.That(shadowkin.LightState, Is.EqualTo(expected));
                Assert.That(em.HasComponent<NightVisionComponent>(mob), Is.EqualTo(expected == ShadowkinLightState.Dark));
            }

            Check(ShadowkinLightState.Dark);
            var source = em.SpawnAttachedTo("FlashlightLantern", map.GridCoords.Offset(Vector2.UnitY));
            lights.SetEnabled(source, true);
            transform.SetWorldRotation(source, Angle.Zero);
            Check(ShadowkinLightState.Annoying);
            transform.SetWorldRotation(source, Angle.FromDegrees(180));
            Check(ShadowkinLightState.Dark);

            // At 45 degrees the cone contributes half of 1.6 * (1 - 1/36)^2, between 0.7 and 0.8.
            lights.SetEnergy(source, 1.6f);
            transform.SetWorldRotation(source, Angle.FromDegrees(45));
            Check(ShadowkinLightState.Low);
            lights.SetEnabled(source, false);

            // The north-facing half of ConeDouble must still illuminate the mob.
            var siren = em.SpawnAttachedTo("SecSiren", map.GridCoords.Offset(-Vector2.UnitY));
            lights.SetEnabled(siren, true);
            Check(ShadowkinLightState.Annoying);
            lights.SetEnabled(siren, false);

            var lamp = em.SpawnAttachedTo(null, map.GridCoords);
            lights.EnsureLight(lamp);
            lights.SetColor(lamp, Color.FromHex("#800080"));
            Check(ShadowkinLightState.Annoying);
            lights.SetColor(lamp, Color.Black);
            Check(ShadowkinLightState.Dark);
            lights.SetColor(lamp, Color.White);
            lights.SetEnergy(lamp, 0f);
            Check(ShadowkinLightState.Dark);
        });
        await pair.CleanReturnAsync();
    }
}
