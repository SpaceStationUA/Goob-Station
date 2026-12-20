// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Doors.Systems;
using Content.Shared.Doors.Components;
using Robust.Shared.Timing;

namespace Content.IntegrationTests.Tests._Pirate.Doors;

[TestFixture]
public sealed class DoorOpeningTimeTest
{
    [Test]
    public async Task BothOpeningPhasesUseOpeningTimes()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var doors = server.System<DoorSystem>();
            var timing = server.ResolveDependency<IGameTiming>();
            foreach (var prototype in new[] { "ShuttersNormal", "WoodDoor", "Airlock" })
            {
                var uid = server.EntMan.SpawnAttachedTo(prototype, map.GridCoords);
                var door = server.EntMan.GetComponent<DoorComponent>(uid);
                doors.SetState(uid, DoorState.Opening, door);
                Assert.That(door.NextStateChange, Is.EqualTo(timing.CurTime + door.OpenTimeOne), prototype);

                doors.OnPartialOpen(uid, door);
                Assert.That(door.NextStateChange, Is.EqualTo(timing.CurTime + door.OpenTimeTwo), prototype);
                server.EntMan.DeleteEntity(uid);
            }
        });

        await pair.CleanReturnAsync();
    }
}
