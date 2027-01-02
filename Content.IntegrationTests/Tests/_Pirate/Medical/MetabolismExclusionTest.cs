// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Body.Components;
using Content.Server.Body.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class MetabolismExclusionTest
{
    [Test]
    public async Task SameTickFiltersOnlyEachPatientsOwnBlood()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var body = server.System<SharedBodySystem>();
            var solutions = server.System<SharedSolutionContainerSystem>();
            var bloodstream = server.System<SharedBloodstreamSystem>();

            Solution Prepare(string reference)
            {
                var uid = em.SpawnAttachedTo("MobHuman", map.GridCoords);
                var blood = em.GetComponent<BloodstreamComponent>(uid);
                bloodstream.ChangeBloodReagents((uid, blood), new Solution([new ReagentQuantity(reference, 2)]));
                Assert.That(solutions.TryGetSolution(uid, blood.BloodSolutionName, out _, out var mixture), Is.True);
                mixture!.CanReact = false;
                mixture.SetContents([new ReagentQuantity("Gold", 2), new ReagentQuantity("Silver", 2)]);

                // Use one filter per patient and two reagents with no metabolism of their own.
                foreach (var organ in body.GetBodyOrganEntityComps<MetabolizerComponent>(uid))
                    organ.Comp1.NextUpdate = server.Timing.CurTime + TimeSpan.FromMinutes(1);
                var lung = body.GetBodyOrganEntityComps<LungComponent>(uid).Single().Owner;
                var filter = em.GetComponent<MetabolizerComponent>(lung);
                filter.RemoveEmpty = true;
                filter.SolutionOnBody = true;
                filter.SolutionName = blood.BloodSolutionName;
                filter.NextUpdate = server.Timing.CurTime;
                return mixture;
            }

            var first = Prepare("Gold");
            var second = Prepare("Silver");
            server.System<MetabolizerSystem>().Update(0f);
            Assert.That(first.GetTotalPrototypeQuantity("Gold").Int(), Is.EqualTo(2));
            Assert.That(first.GetTotalPrototypeQuantity("Silver").Int(), Is.EqualTo(1));
            Assert.That(second.GetTotalPrototypeQuantity("Gold").Int(), Is.EqualTo(1));
            Assert.That(second.GetTotalPrototypeQuantity("Silver").Int(), Is.EqualTo(2));
        });
        await pair.CleanReturnAsync();
    }
}
