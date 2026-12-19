// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.CrewChoice;
using Content.Server.Nuke;
using Content.Shared.Atmos;
using Content.Shared.Mind;
using Content.Shared.Station.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.CrewChoice;

[TestFixture]
public sealed class MobilizationTest
{
    [TestCase(0, 0, false)]
    [TestCase(1, 1, true)]
    [TestCase(9, 10, false)]
    [TestCase(90, 100, false)]
    [TestCase(91, 100, true)]
    [TestCase(10, 11, true)]
    [TestCase(10, 9, false)]
    public void MoreThanNineTenthsMustEvacuate(int escaped, int alive, bool success)
    {
        Assert.That(MobilizationSystem.MetQuota(escaped, alive), Is.EqualTo(success));
    }

    [Test]
    public void ExcludesVacuumAndUnsafeAtmosphere()
    {
        Assert.That(MobilizationSystem.Habitable(null), Is.False);
        var air = new GasMixture(2500f) { Temperature = 293 };
        Assert.That(MobilizationSystem.Habitable(air), Is.False);
        air.SetMoles(Gas.Nitrogen, 100);
        Assert.That(MobilizationSystem.Habitable(air), Is.False);
        air.SetMoles(Gas.Nitrogen, 80);
        air.SetMoles(Gas.Oxygen, 21);
        Assert.That(MobilizationSystem.Habitable(air));
        air.Temperature = 350;
        Assert.That(MobilizationSystem.Habitable(air), Is.False);
    }

    [Test]
    public async Task SurvivingOnAnUnrelatedOrDestroyedStationDoesNotCount()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var other = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var station = map.GridCoords.EntityId;
            var team = em.System<MobilizationSystem>();
            em.EnsureComponent<StationMemberComponent>(station).Station = station;
            var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = em.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, body, mind: mind.Comp);
            em.AddComponent<CrewAssignmentComponent>(mind.Owner).Station = station;
            Assert.That(team.CountSurvivors(station), Is.EqualTo((0, 1)));
            Assert.That(team.CountSurvivors(other.GridCoords.EntityId), Is.EqualTo((0, 0)));
            Assert.That(team.Stayed(station, mind.Comp));
            Assert.That(team.Stayed(other.GridCoords.EntityId, mind.Comp), Is.False);
            em.EventBus.RaiseLocalEvent(new NukeExplodedEvent { OwningStation = station });
            Assert.That(team.Stayed(station, mind.Comp), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
