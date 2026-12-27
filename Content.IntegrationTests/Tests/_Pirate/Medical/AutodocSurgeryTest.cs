// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Shitmed.Autodoc.Components;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Standing;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class AutodocSurgeryTest
{
    [Test]
    public async Task AutodocResumesAfterTendingAndFinishesAfterCautery()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            const string surgery = "SurgeryTendWoundsBrute";
            var entities = server.EntMan;
            var machine = entities.SpawnEntity("Autodoc", map.GridCoords);
            var patient = entities.SpawnEntity("MobHuman", map.GridCoords);
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Chest).Single().Id;
            server.System<StandingStateSystem>().Down(patient, playSound: false, dropHeldItems: false);
            entities.EnsureComponent<IncisionOpenComponent>(chest);
            var wounds = server.System<WoundSystem>();
            Assert.That(wounds.TryInduceWound(chest, "Blunt", 8, out _), Is.True);
            wounds.TryHaltAllBleeding(chest);
            var active = entities.EnsureComponent<ActiveAutodocComponent>(machine);

            // Finish each do-after synchronously, without passive healing or patient movement between ticks.
#pragma warning disable RA0002 // Seed the in-progress program as StartSurgeryOrThrow would.
            active.CurrentSurgery = (patient, chest, surgery);
            active.Waiting = true;
#pragma warning restore RA0002
            for (var cycle = 0; cycle < 10; cycle++)
            {
                var repeat = FinishStep("SurgeryStepRepairBruteTissue");
                Assert.That(active.Waiting, Is.EqualTo(repeat));
                if (!repeat)
                    break;
            }

            Assert.That(active.Waiting, Is.False);
            Assert.That(active.ProgramStep, Is.Zero);
            Assert.That(active.CurrentSurgery, Is.Not.Null);
            Assert.That(FinishStep("SurgeryStepSealTendWound"), Is.False);
            Assert.That(entities.HasComponent<IncisionOpenComponent>(chest), Is.False);
            Assert.That(active.CurrentSurgery, Is.Null);
            Assert.That(active.ProgramStep, Is.EqualTo(1));
            entities.DeleteEntity(patient);
            entities.DeleteEntity(machine);

            bool FinishStep(string step)
            {
                var ev = new SurgeryDoAfterEvent(surgery, step, false, entities.GetNetEntity(chest));
                var action = new DoAfterArgs(entities, machine, TimeSpan.Zero, ev, patient, patient)
                {
                    DistanceThreshold = null,
                };
                Assert.That(server.System<SharedDoAfterSystem>().TryStartDoAfter(action), Is.True);
                Assert.That(ev.Handled, Is.True);
                return ev.Repeat;
            }
        });

        await pair.CleanReturnAsync();
    }
}
