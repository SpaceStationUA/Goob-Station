// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Guidebook.Components;
using Content.Goobstation.Common.MartialArts;
using Content.Goobstation.Shared.MartialArts.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.MartialArts;

[TestFixture]
public sealed class DragonKungFuGuideTest
{
    [Test]
    public async Task BeltAndManualOpenTheGuideForTheStyleTheyTeach()
    {
        await using var pair = await PoolManager.GetServerClient();
        var client = pair.Client;
        await client.WaitAssertion(() =>
        {
            var factory = client.EntMan.ComponentFactory;
            foreach (var (id, message) in new[]
                     {
                         ("ClothingBeltHOSCQC", "hos-belt-dragon-success-learned"),
                         ("BSOManual", "dragon-success-learned"),
                     })
            {
                var item = client.ProtoMan.Index<EntityPrototype>(id);
                Assert.That(item.TryGetComponent<GrantKungFuDragonComponent>(out var grant, factory), Is.True, id);
                Assert.That(grant!.MartialArtsForm, Is.EqualTo(MartialArtsForms.KungFuDragon), id);
                Assert.That(grant.LearnMessage?.Id, Is.EqualTo(message), id);
                Assert.That(item.TryGetComponent<GuideHelpComponent>(out var help, factory), Is.True, id);
                Assert.That(help!.Guides, Is.Not.Empty, id);
                Assert.That(help.Guides[0].Id, Is.EqualTo("DragonKungFu"), id);
            }
        });
        await pair.CleanReturnAsync();
    }
}
