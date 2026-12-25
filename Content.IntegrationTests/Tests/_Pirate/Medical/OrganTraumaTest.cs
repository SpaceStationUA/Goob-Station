// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Body.Organ;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.FixedPoint;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class OrganTraumaTest
{
    [Test]
    public async Task DeletedTargetIsOmittedFromStateAndStopsBlockingHealing()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var trauma = server.System<TraumaSystem>();
            var human = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var part = server.System<SharedBodySystem>().GetBodyChildrenOfType(human, BodyPartType.Groin).Single().Id;
            var woundable = entities.GetComponent<WoundableComponent>(part);
            // A separate target lets us simulate deletion without the normal organ removal event.
            var target = entities.SpawnEntity("OrganHumanLiver", MapCoordinates.Nullspace);
            Assert.That(trauma.TryInflictOrganTrauma((part, woundable), target, TraumaSystem.OrganDamage, 20), Is.True);
            Assert.That(trauma.TryGetWoundableTrauma(part, out var injuries, TraumaSystem.OrganDamage), Is.True);
            var injury = injuries!.Single().Comp;
            Assert.That(trauma.HasHealingBlockingTrauma(part), Is.True);

            entities.DeleteEntity(target);
            var state = (TraumaComponentState) entities.GetComponentState(entities.EventBus, injury, null, default)!;
            Assert.That(state.TraumaTarget, Is.Null);
            Assert.That(state.HoldingWoundable, Is.EqualTo(entities.GetNetEntity(part)));
            Assert.That(trauma.HasHealingBlockingTrauma(part), Is.False);
            Assert.That(trauma.HasWoundableTrauma(part, TraumaSystem.OrganDamage), Is.False);
            entities.DeleteEntity(human);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ExtractedOrganCanOnlyBeTreatedAfterReinsertion()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var trauma = server.System<TraumaSystem>();
            var surgery = server.System<SurgerySystem>();
            var human = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var part = body.GetBodyChildrenOfType(human, BodyPartType.Groin).Single().Id;
            var woundable = entities.GetComponent<WoundableComponent>(part);
            var (liver, organ) = body.GetPartOrgans(part).Single(o => o.Component.SlotId == "liver");
            var procedure = surgery.GetSingleton("SurgeryHealOrgans")!.Value;
            var step = surgery.GetSingleton("SurgeryStepHealOrgans")!.Value;

            bool NeedsTreatment()
            {
                var check = new SurgeryStepCompleteCheckEvent(human, part, procedure);
                entities.EventBus.RaiseLocalEvent(step, ref check);
                return check.Cancelled;
            }

            Assert.That(trauma.TryInflictOrganTrauma((part, woundable), liver, TraumaSystem.OrganDamage, 20), Is.True);
            Assert.That(trauma.TryGetWoundableTrauma(part, out var injuries, TraumaSystem.OrganDamage), Is.True);
            Assert.That(trauma.TryCreateOrganDamageModifier(liver, 20, injuries!.Single().Owner, TraumaSystem.OrganWoundDamage), Is.True);
            var damaged = organ.OrganIntegrity;
            Assert.That(NeedsTreatment(), Is.True);

            Assert.That(body.RemoveOrgan(liver), Is.True);
            Assert.That(NeedsTreatment(), Is.False);
            Assert.That(trauma.HasHealingBlockingTrauma(part), Is.False);
            Assert.That(organ.OrganIntegrity, Is.EqualTo(damaged));

            Assert.That(body.InsertOrgan(part, liver, organ.SlotId), Is.True);
            Assert.That(NeedsTreatment(), Is.True);
            Assert.That(organ.OrganIntegrity, Is.EqualTo(damaged));
            var heal = new SurgeryStepEvent(human, human, part, human, procedure, step, false);
            entities.EventBus.RaiseLocalEvent(step, ref heal);
            Assert.That(organ.OrganIntegrity, Is.EqualTo(organ.IntegrityCap));
            Assert.That(NeedsTreatment(), Is.False);
            entities.DeleteEntity(human);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TransplantedDeadBrainStillRequiresBrainRepair()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var trauma = server.System<TraumaSystem>();
            var surgery = server.System<SurgerySystem>();
            var patient = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var head = body.GetBodyChildrenOfType(patient, BodyPartType.Head).Single().Id;
            var (brain, organ) = body.GetPartOrgans(head).Single(o => o.Component.SlotId == "brain");
            Assert.That(trauma.TrySetOrganDamageModifier(brain, organ.IntegrityCap, patient, "TestDamage"), Is.True);
            Assert.That(trauma.HasWoundableTrauma(head, TraumaSystem.Braindeath), Is.True);
            Assert.That(body.RemoveOrgan(brain), Is.True);
            Assert.That(trauma.HasWoundableTrauma(head, TraumaSystem.Braindeath), Is.False);
            Assert.That(body.InsertOrgan(head, brain, organ.SlotId), Is.True);
            Assert.That(entities.HasComponent<DebrainedComponent>(patient), Is.True);
            Assert.That(trauma.HasWoundableTrauma(head, TraumaSystem.Braindeath), Is.True);

            var procedure = surgery.GetSingleton("SurgeryRepairBrainDamage")!.Value;
            var step = surgery.GetSingleton("SurgeryStepRepairBrain")!.Value;
            var repair = new SurgeryStepEvent(patient, patient, head, patient, procedure, step, false);
            entities.EventBus.RaiseLocalEvent(step, ref repair);
            Assert.That(organ.OrganIntegrity, Is.EqualTo(organ.IntegrityCap));
            Assert.That(entities.HasComponent<DebrainedComponent>(patient), Is.False);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TreatmentSharesOneBudgetWithinTheSelectedPart()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var trauma = server.System<TraumaSystem>();
            var surgery = server.System<SurgerySystem>();
            var human = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var groin = body.GetBodyChildrenOfType(human, BodyPartType.Groin).Single().Id;

            void Injure(EntityUid part, string slot)
            {
                var organ = body.GetPartOrgans(part).Single(o => o.Component.SlotId == slot).Id;
                var woundable = entities.GetComponent<WoundableComponent>(part);
                Assert.That(trauma.TryInflictOrganTrauma((part, woundable), organ, TraumaSystem.OrganDamage, 45), Is.True);
                Assert.That(trauma.TryGetWoundableTrauma(part, out var injuries, TraumaSystem.OrganDamage), Is.True);
                var owner = injuries!.Single(injury => injury.Comp.TraumaTarget == organ).Owner;
                Assert.That(trauma.TryCreateOrganDamageModifier(organ, 45, owner, TraumaSystem.OrganWoundDamage), Is.True);
            }

            Injure(chest, "heart");
            Injure(chest, "lungs");
            Injure(groin, "liver");
            var procedure = surgery.GetSingleton("SurgeryHealOrgans")!.Value;
            var step = surgery.GetSingleton("SurgeryStepHealOrgans")!.Value;
            var heal = new SurgeryStepEvent(human, human, chest, human, procedure, step, false);
            entities.EventBus.RaiseLocalEvent(step, ref heal);
            var remaining = body.GetPartOrgans(chest)
                .Aggregate(FixedPoint2.Zero, (sum, o) => sum + o.Component.IntegrityCap - o.Component.OrganIntegrity);
            Assert.That(remaining, Is.EqualTo(FixedPoint2.New(60)));
            var liver = body.GetPartOrgans(groin).Single(o => o.Component.SlotId == "liver").Component;
            Assert.That(liver.IntegrityCap - liver.OrganIntegrity, Is.EqualTo(FixedPoint2.New(45)));
            entities.DeleteEntity(human);
        });
        await pair.CleanReturnAsync();
    }
}
