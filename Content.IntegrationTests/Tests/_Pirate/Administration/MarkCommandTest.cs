// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using Content.IntegrationTests.Tests.Toolshed;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Administration;

[TestFixture]
public sealed class MarkCommandTest : ToolshedTest
{
    [Test]
    public async Task SelectionSkipsDeletedEntitiesAndKeepsDistinctLiveTargets()
    {
        await Server.WaitAssertion(() =>
        {
            var entities = Server.EntMan;
            var first = entities.Spawn(null, MapCoordinates.Nullspace);
            var second = entities.Spawn(null, MapCoordinates.Nullspace);
            var third = entities.Spawn(null, MapCoordinates.Nullspace);

            Assert.That(Toolshed.InvokeCommand(this, "mark:set", first, out _), Is.True);
            Assert.That(Toolshed.InvokeCommand(this, "mark:appendget", new[] { first, second, third, second }, out var selection), Is.True);
            Assert.That(selection, Is.EqualTo(new[] { first, second, third }));

            entities.DeleteEntity(first);
            entities.QueueDeleteEntity(second);
            Assert.That(InvokeCommand<IEnumerable<EntityUid>>("marked"), Is.EqualTo(new[] { third }));

            Assert.That(Toolshed.InvokeCommand(this, "mark:appendget", first, out selection), Is.True);
            Assert.That(selection, Is.EqualTo(new[] { third }));
            Assert.That(Toolshed.InvokeCommand(this, "mark:rmget", third, out selection), Is.True);
            Assert.That(selection, Is.Empty);
            entities.DeleteEntity(third);
        });
    }
}
