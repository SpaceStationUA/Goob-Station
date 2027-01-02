// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class BodyOrganQueryTest
{
    [Test]
    public async Task OrganSnapshotsFollowTransplantsAndDetachedParts()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var body = server.System<SharedBodySystem>();
            var human = server.EntMan.SpawnAttachedTo("MobHuman", map.GridCoords);

            void CheckOrder()
            {
                var expected = body.GetBodyOrgans(human).ToArray();
                var snapshot = body.GetBodyOrganEntityComps<TransformComponent>(human);
                Assert.That(snapshot.Select(x => x.Owner), Is.EqualTo(expected.Select(x => x.Id)));
                Assert.That(snapshot.Select(x => x.Comp2), Is.EqualTo(expected.Select(x => x.Component)));
            }

            CheckOrder();
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var (lung, organ) = body.GetPartOrgans(chest).Single(x => x.Component.SlotId == "lungs");
            var slot = organ.SlotId;
            var before = body.GetBodyOrganEntityComps<LungComponent>(human);
            Assert.That(before.Single().Owner, Is.EqualTo(lung));

            Assert.That(body.RemoveOrgan(lung), Is.True);
            CheckOrder();
            Assert.That(body.GetBodyOrganEntityComps<LungComponent>(human), Is.Empty);
            Assert.That(before.Single().Owner, Is.EqualTo(lung));

            Assert.That(body.InsertOrgan(chest, lung, slot), Is.True);
            CheckOrder();
            Assert.That(body.GetBodyOrganEntityComps<LungComponent>(human).Single().Owner, Is.EqualTo(lung));

            var head = body.GetBodyChildrenOfType(human, BodyPartType.Head).Single().Id;
            Assert.That(body.GetBodyOrganEntityComps<BrainComponent>(human), Has.Count.EqualTo(1));
            Assert.That(body.TryDetachPart(head), Is.True);
            CheckOrder();
            Assert.That(body.GetBodyOrganEntityComps<BrainComponent>(human), Is.Empty);
            Assert.That(body.GetBodyOrganEntityComps<TransformComponent>(head), Is.Empty);
        });
        await pair.CleanReturnAsync();
    }
}
