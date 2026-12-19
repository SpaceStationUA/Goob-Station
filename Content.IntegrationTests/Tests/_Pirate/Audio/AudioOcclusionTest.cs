// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client._Pirate.AudioMuffle;

namespace Content.IntegrationTests.Tests._Pirate.Audio;

[TestFixture]
public sealed class AudioOcclusionTest
{
    [Test]
    public async Task OnlySoundsFromTheSameEntityShareOcclusionHistory()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var client = pair.Client;

        await client.WaitAssertion(() =>
        {
            var audio = client.System<AudioMuffleSystem>();

            // Static sounds at different positions can share the same coordinate parent.
            foreach (var parent in new[] { map.CGridUid, map.CMapUid })
            {
                Assert.That(audio.SmoothOcclusion(parent, 2f), Is.EqualTo(2f));
                Assert.That(audio.SmoothOcclusion(parent, 8f), Is.EqualTo(8f));
            }

            var source = client.EntMan.SpawnAtPosition(null, map.CGridCoords);
            Assert.That(audio.SmoothOcclusion(source, 2f), Is.EqualTo(2f));
            Assert.That(audio.SmoothOcclusion(source, 8f), Is.GreaterThanOrEqualTo(2f).And.LessThan(8f));
            client.EntMan.DeleteEntity(source);
        });

        await pair.CleanReturnAsync();
    }
}
