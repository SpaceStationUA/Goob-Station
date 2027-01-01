// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared.FixedPoint;
using Content.Server._Shitmed.Medical.Surgery;
using Content.Server._Shitmed.Medical.Trauma;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared._Shitmed.Medical.Surgery.Conditions;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Components;
using Content.Shared._Shitmed.Medical.Surgery.Pain.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Steps;
using Content.Shared._Shitmed.Medical.Surgery.Steps.Parts;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Components;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage.Components;
using Content.Shared.Movement.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Medical;

[TestFixture]
public sealed class SurgeryRegressionTest
{
    [TestCase(BodyPartType.Leg)]
    [TestCase(BodyPartType.Foot)]
    public async Task MovementReflectsBoneDamageAndHealingImmediately(BodyPartType partType)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var human = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var body = server.System<SharedBodySystem>();
            var trauma = server.System<TraumaSystem>();
            var part = body.GetBodyChildrenOfType(human, partType, symmetry: BodyPartSymmetry.Left).Single().Id;
            var bone = entities.GetComponent<WoundableComponent>(part).Bone.ContainedEntities.Single();
            var integrity = entities.GetComponent<BoneComponent>(bone).IntegrityCap;
            var movement = entities.GetComponent<MovementSpeedModifierComponent>(human);
            var walk = movement.BaseWalkSpeed;
            var sprint = movement.BaseSprintSpeed;

            Assert.That(trauma.ApplyDamageToBone(bone, integrity), Is.True);
            Assert.That(movement.BaseWalkSpeed, Is.LessThan(walk));
            Assert.That(movement.BaseSprintSpeed, Is.LessThan(sprint));
            Assert.That(trauma.ApplyDamageToBone(bone, -integrity), Is.True);
            Assert.That(movement.BaseWalkSpeed, Is.EqualTo(walk).Within(0.001f));
            Assert.That(movement.BaseSprintSpeed, Is.EqualTo(sprint).Within(0.001f));

            Assert.That(trauma.SetBoneIntegrity(bone, FixedPoint2.Zero), Is.True);
            Assert.That(movement.BaseWalkSpeed, Is.LessThan(walk));
            Assert.That(trauma.SetBoneIntegrity(bone, integrity), Is.True);
            Assert.That(movement.BaseWalkSpeed, Is.EqualTo(walk).Within(0.001f));
            entities.DeleteEntity(human);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BoneSurgeryTracksServerProgressEvenWithoutATraumaEntity()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var entities = server.EntMan;
        EntityUid patient = default, surgeon = default, part = default, bone = default;
        await server.WaitAssertion(() =>
        {
            patient = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            surgeon = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, surgeon);
            part = server.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Head).Single().Id;
            bone = entities.GetComponent<WoundableComponent>(part).Bone.ContainedEntities.Single();
            var trauma = server.System<TraumaSystem>();
            Assert.That(trauma.ApplyDamageToBone(bone, 10), Is.True);
            Assert.That(trauma.HasWoundableTrauma(part, TraumaSystem.BoneDamage), Is.False);
            entities.EnsureComponent<IncisionOpenComponent>(part);
            entities.EnsureComponent<SkinRetractedComponent>(part);
            server.System<SharedUserInterfaceSystem>().OpenUi(patient, SurgeryUIKey.Key, surgeon);
        });

        await pair.RunTicksSync(80);
        await server.WaitAssertion(() =>
        {
            Assert.That(GetState().Choices[entities.GetNetEntity(part)]["SurgeryMendBones"], Is.Zero);
            // Only the steps change, so the periodic refresh must compare progress as well as IDs.
            entities.EnsureComponent<BonesSawedComponent>(part);
            entities.EnsureComponent<InternalBleedersClampedComponent>(part);
        });

        await pair.RunTicksSync(80);
        await server.WaitAssertion(() =>
        {
            var progress = GetState().Choices[entities.GetNetEntity(part)];
            Assert.That(progress["SurgeryMendBones"], Is.EqualTo(2));
            var surgery = server.System<SurgerySystem>();
            var procedure = surgery.GetSingleton("SurgeryMendBones")!.Value;
            var step = surgery.GetSingleton("SurgeryStepMendBones")!.Value;
            var treat = new SurgeryStepEvent(surgeon, patient, part, surgeon, procedure, step, false);
            entities.EventBus.RaiseLocalEvent(step, ref treat);
            var healed = entities.GetComponent<BoneComponent>(bone);
            Assert.That(healed.BoneIntegrity, Is.EqualTo(healed.IntegrityCap));
            Assert.That(surgery.GetNextStep(patient, part, procedure, surgeon), Is.Null);

            // Simulate a client that sees a healthy bone while the server still requests treatment.
            Assert.That(surgery.GetNextStep(patient, part, procedure, surgeon, progress)?.Step, Is.EqualTo(2));
            var valid = new SurgeryValidEvent(patient, part);
            entities.EventBus.RaiseLocalEvent(procedure, ref valid);
            Assert.That(valid.Cancelled, Is.True);
            server.PlayerMan.SetAttachedEntity(pair.Player!, null);
            entities.DeleteEntity(surgeon);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();

        SurgeryBuiState GetState()
        {
            var ui = server.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<SurgeryBuiState>(patient, SurgeryUIKey.Key, out var state), Is.True);
            return state!;
        }
    }

    [Test]
    public async Task LeftFootShrapnelCanBeExtractedAndStopsConstantBleeding()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var patient = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var foot = server.System<SharedBodySystem>()
                .GetBodyChildrenOfType(patient, BodyPartType.Foot, symmetry: BodyPartSymmetry.Left).Single().Id;
            var trauma = server.System<TraumaSystem>();
            var surgery = server.System<SurgerySystem>();
            var procedure = surgery.GetSingleton("SurgeryExtractForeignBody")!.Value;
            var step = surgery.GetSingleton("SurgeryStepExtractForeignBody")!.Value;
            var woundable = entities.GetComponent<WoundableComponent>(foot);
            Assert.That(trauma.TryInflictTrauma((foot, woundable), "Shrapnel", 40), Is.True);
            Assert.That(entities.HasComponent<ConstantBleedComponent>(patient), Is.True);
            entities.EnsureComponent<IncisionOpenComponent>(foot);
            entities.EnsureComponent<SkinRetractedComponent>(foot);

            var valid = new SurgeryValidEvent(patient, foot);
            entities.EventBus.RaiseLocalEvent(procedure, ref valid);
            Assert.That(valid.Cancelled, Is.False);
            Assert.That(surgery.GetNextStep(patient, foot, procedure, patient)?.Step, Is.Zero);
            var extract = new SurgeryStepEvent(patient, patient, foot, patient, procedure, step, false);
            entities.EventBus.RaiseLocalEvent(step, ref extract);
            Assert.That(trauma.HasWoundableTrauma(foot, "Shrapnel"), Is.False);
            Assert.That(entities.HasComponent<ConstantBleedComponent>(patient), Is.False);
            Assert.That(surgery.GetNextStep(patient, foot, procedure, patient), Is.Null);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RemovingShrapnelPreservesOtherBleedingAfterHealing(bool fullyHealed)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var entities = server.EntMan;
        var map = await pair.CreateTestMap();
        EntityUid patient = default;
        await server.WaitAssertion(() =>
        {
            patient = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var foot = server.System<SharedBodySystem>()
                .GetBodyChildrenOfType(patient, BodyPartType.Foot, symmetry: BodyPartSymmetry.Left).Single().Id;
            var woundable = entities.GetComponent<WoundableComponent>(foot);
            server.System<SharedBloodstreamSystem>().TryModifyBleedAmount(patient, 2f);
            Assert.That(server.System<TraumaSystem>().TryInflictTrauma((foot, woundable), "Shrapnel", 40), Is.True);
        });

        // Wait for the trauma tick (1 s) before natural clotting starts (3 s).
        await pair.RunTicksSync(server.Timing.TickRate + 2);
        await server.WaitAssertion(() =>
        {
            var blood = entities.GetComponent<BloodstreamComponent>(patient);
            var trauma = server.System<TraumaSystem>();
            Assert.That(trauma.TryGetBodyTraumas(patient, out var fragments, "Shrapnel"), Is.True);
            var fragment = fragments!.Single();
            var amount = entities.GetComponent<TraumaBloodlossComponent>(fragment.Owner).Amount;
            Assert.That(blood.BleedAmountNotFromWounds, Is.EqualTo(2f + amount).Within(0.001f));
            var system = server.System<SharedBloodstreamSystem>();
            if (fullyHealed)
            {
                system.TryModifyBleedAmount(patient, -blood.BleedAmountNotFromWounds);
                system.TryModifyBleedAmount(patient, 0.5f);
            }
            else
                system.TryModifyBleedAmount(patient, -0.5f);

            trauma.RemoveTrauma(fragment);
            Assert.That(blood.BleedAmountNotFromWounds, Is.EqualTo(fullyHealed ? 0.5f : 1.5f).Within(0.001f));
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OpenIncisionDoesNotOfferWoundTreatmentOnNonWoundableParts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var bear = entities.SpawnEntity("MobBearSpace", MapCoordinates.Nullspace);
            var legs = server.System<SharedBodySystem>().GetBodyChildrenOfType(bear, BodyPartType.Leg).Single().Id;
            Assert.That(entities.HasComponent<WoundableComponent>(legs), Is.False);
            entities.EnsureComponent<IncisionOpenComponent>(legs);
            var surgery = server.System<SurgerySystem>();
            foreach (var id in new[] { "SurgeryTendWoundsBrute", "SurgeryTendWoundsBurn" })
            {
                var valid = new SurgeryValidEvent(bear, legs);
                entities.EventBus.RaiseLocalEvent(surgery.GetSingleton(id)!.Value, ref valid);
                Assert.That(valid.Cancelled, Is.True, id);
            }
            entities.DeleteEntity(bear);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StitchesRemainAvailableAfterClampingTheLastBleed()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var patient = entities.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var part = server.System<SharedBodySystem>().GetBodyChildrenOfType(patient, BodyPartType.Chest).Single().Id;
            var surgery = server.System<SurgerySystem>();
            var procedure = surgery.GetSingleton("SurgeryStopBloodOutput")!.Value;
            entities.EnsureComponent<IncisionOpenComponent>(part);
            entities.EnsureComponent<SkinRetractedComponent>(part);
            entities.EnsureComponent<BleedersClampedComponent>(part);
            var clamped = new SurgeryValidEvent(patient, part);
            entities.EventBus.RaiseLocalEvent(procedure, ref clamped);
            Assert.That(clamped.Cancelled, Is.False);
            Assert.That(surgery.GetNextStep(patient, part, procedure, patient)?.Step, Is.EqualTo(1));
            entities.RemoveComponent<BleedersClampedComponent>(part);
            var closed = new SurgeryValidEvent(patient, part);
            entities.EventBus.RaiseLocalEvent(procedure, ref closed);
            Assert.That(closed.Cancelled, Is.True);
            entities.DeleteEntity(patient);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OpenIncisionRemainsCompleteWithoutTemporaryPain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var surgery = server.System<SurgerySystem>();
            var human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var incision = surgery.GetSingleton("SurgeryOpenIncision")!.Value;

            Assert.That(surgery.GetNextStep(human, chest, incision, human)?.Step, Is.EqualTo(0));
            entMan.EnsureComponent<IncisionOpenComponent>(chest);
            Assert.That(surgery.GetNextStep(human, chest, incision, human)?.Step, Is.EqualTo(1));
            entMan.EnsureComponent<SkinRetractedComponent>(chest);

            // Reopening the UI must accept the persistent incision even after SurgeryPain expires.
            Assert.That(surgery.GetNextStep(human, chest, incision, human), Is.Null);
            entMan.RemoveComponent<IncisionOpenComponent>(chest);
            Assert.That(surgery.GetNextStep(human, chest, incision, human)?.Step, Is.EqualTo(0));
            entMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

    [TestCase("Blunt", "SurgeryStepRepairBruteTissue")]
    [TestCase("Heat", "SurgeryStepRepairBurnTissue")]
    public async Task TendingCompletesWhenOnlyUnhealableWoundsRemain(string damageType, string stepId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var surgery = server.System<SurgerySystem>();
            var wounds = server.System<WoundSystem>();
            var human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            Assert.That(wounds.TryInduceWound(chest, damageType, 10, out var wound), Is.True);
            wounds.TryHaltAllBleeding(chest);
            var step = surgery.GetSingleton(stepId)!.Value;

            var healable = new SurgeryStepCompleteCheckEvent(human, chest, EntityUid.Invalid);
            entMan.EventBus.RaiseLocalEvent(step, ref healable);
            Assert.That(healable.Cancelled, Is.True);

            wound!.Value.Comp.CanBeHealed = false;
            var blocked = new SurgeryStepCompleteCheckEvent(human, chest, EntityUid.Invalid);
            entMan.EventBus.RaiseLocalEvent(step, ref blocked);
            Assert.That(blocked.Cancelled, Is.False);
            entMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TendingCompletesAtTheTraumaHealingFloor()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var woundable = entMan.GetComponent<WoundableComponent>(chest);
            var wounds = server.System<WoundSystem>();
            Assert.That(wounds.TryInduceWound(chest, "Blunt", 20, out var wound), Is.True);
            var bone = woundable.Bone.ContainedEntities.Single();
            entMan.GetComponent<BoneComponent>(bone).BoneSeverity = BoneSeverity.Cracked;
            var inflicter = entMan.EnsureComponent<TraumaInflicterComponent>(wound!.Value);
            server.System<TraumaSystem>().AddTrauma(bone, (chest, woundable), (wound.Value, inflicter), TraumaSystem.BoneDamage, 20);
            wounds.TryHaltAllBleeding(chest);

            Assert.That(wounds.GetWoundableSeverityPoint(chest, damageGroup: "Brute", healable: true),
                Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(wounds.TryHealWoundsOnWoundable(chest, 100, out var healed), Is.True);
            Assert.That(healed, Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(wound.Value.Comp.WoundSeverityPoint, Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(wounds.GetWoundableSeverityPoint(chest, damageGroup: "Brute", healable: true),
                Is.EqualTo(FixedPoint2.Zero));
            var check = new SurgeryStepCompleteCheckEvent(human, chest, EntityUid.Invalid);
            entMan.EventBus.RaiseLocalEvent(server.System<SurgerySystem>().GetSingleton("SurgeryStepRepairBruteTissue")!.Value,
                ref check);
            Assert.That(check.Cancelled, Is.False);
            entMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HaltedBleedingDoesNotRestartOnUpdateButNewDamageCanReopenIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        EntityUid human = default;
        EntityUid chest = default;
        Entity<WoundComponent> wound = default;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            chest = server.System<SharedBodySystem>().GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            var wounds = server.System<WoundSystem>();
            Assert.That(wounds.TryInduceWound(chest, "Slash", 10, out var induced), Is.True);
            wound = induced!.Value;
            Assert.That(entMan.GetComponent<BleedInflicterComponent>(wound).IsBleeding, Is.True);
            Assert.That(wounds.TryHaltAllBleeding(chest), Is.True);
        });

        await server.WaitRunTicks(90);

        await server.WaitAssertion(() =>
        {
            var bleeds = server.EntMan.GetComponent<BleedInflicterComponent>(wound);
            Assert.That(bleeds.IsBleeding, Is.False);
            Assert.That(bleeds.BleedingAmount, Is.EqualTo(FixedPoint2.Zero));
            var severity = wound.Comp.WoundSeverityPoint;
            var unchanged = new WoundSeverityPointChangedEvent(wound.Comp, severity, severity);
            server.EntMan.EventBus.RaiseLocalEvent(wound, ref unchanged);
            Assert.That(bleeds.IsBleeding, Is.False);

            // New damage can overflow a capped wound without increasing its stored severity.
            var overflow = new WoundSeverityPointChangedEvent(wound.Comp, severity, severity, FixedPoint2.New(1));
            server.EntMan.EventBus.RaiseLocalEvent(wound, ref overflow);
            Assert.That(bleeds.IsBleeding, Is.True);
            server.System<WoundSystem>().TryHaltAllBleeding(chest);
            Assert.That(server.System<WoundSystem>().TryInduceWound(chest, "Slash", 1, out _), Is.True);
            Assert.That(bleeds.IsBleeding, Is.True);
            server.EntMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

    [TestCase("MobHuman", "SurgeryAttachLeftLeg", "left leg", BodyPartSymmetry.Left)]
    [TestCase("MobExperiment", "SurgeryAttachLeftLeg", "left leg", BodyPartSymmetry.Left)]
    [TestCase("MobExperiment", "SurgeryAttachRightLeg", "right leg", BodyPartSymmetry.Right)]
    public async Task MissingLegCanBeReattachedToItsActualParent(string prototype,
        string surgeryId, string slot, BodyPartSymmetry symmetry)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var surgery = server.System<SurgerySystem>();
            var patient = entMan.SpawnEntity(prototype, MapCoordinates.Nullspace);
            var leg = body.GetBodyChildrenOfType(patient, BodyPartType.Leg, symmetry: symmetry).Single().Id;
            var parent = body.GetParentPartOrNull(leg)!.Value;
            var procedure = surgery.GetSingleton(surgeryId)!.Value;

            var attached = new SurgeryValidEvent(patient, parent);
            entMan.EventBus.RaiseLocalEvent(procedure, ref attached);
            Assert.That(attached.Cancelled, Is.True);
            Assert.That(body.DetachPart(parent, slot, leg), Is.True);

            var missing = new SurgeryValidEvent(patient, parent);
            entMan.EventBus.RaiseLocalEvent(procedure, ref missing);
            Assert.That(missing.Cancelled, Is.False);
            var wrongParent = body.GetBodyChildrenOfType(patient, BodyPartType.Head).Single().Id;
            var invalid = new SurgeryValidEvent(patient, wrongParent);
            entMan.EventBus.RaiseLocalEvent(procedure, ref invalid);
            Assert.That(invalid.Cancelled, Is.True);
            Assert.That(body.AttachPart(parent, slot, leg), Is.True);
            entMan.DeleteEntity(patient);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PainReliefKeepsUninjuredArmHealthyOnHud()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var arm = body.GetBodyChildrenOfType(human, BodyPartType.Arm, symmetry: BodyPartSymmetry.Left).Single().Id;
            var woundable = entMan.GetComponent<WoundableComponent>(arm);
            var nerve = entMan.GetComponent<NerveComponent>(arm);
            Assert.That(woundable.WoundableIntegrity, Is.EqualTo(woundable.IntegrityCap));
            Assert.That(server.System<PainSystem>().TryAddPainFeelsModifier(
                nerve.ParentedNerveSystem, "PainSuppressant", arm, -0.04f), Is.True);
            Assert.That(entMan.GetComponent<TargetingComponent>(human).BodyStatus[TargetBodyPart.LeftArm],
                Is.EqualTo(WoundableSeverity.Healthy));
            entMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ScannersReportResidualWoundsWithoutStoredDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var wounds = server.System<WoundSystem>();
            var human = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(human, BodyPartType.Chest).Single().Id;
            Assert.That(wounds.TryInduceWound(chest, "Blunt", 40, out _), Is.True);
            Assert.That(entMan.GetComponent<DamageableComponent>(chest).TotalDamage, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(wounds.GetWoundableStatesOnBody(human)[TargetBodyPart.Chest], Is.Not.EqualTo(WoundableSeverity.Healthy));
            Assert.That(wounds.GetDamageableStatesOnBody(human)[TargetBodyPart.Chest],
                Is.EqualTo(wounds.GetWoundableStatesOnBody(human)[TargetBodyPart.Chest]));
            entMan.DeleteEntity(human);
        });

        await pair.CleanReturnAsync();
    }

}
