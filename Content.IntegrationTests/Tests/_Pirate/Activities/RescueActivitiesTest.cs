// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.IntegrationTests.Tests.Helpers;
using Content.Server._Pirate.MedicalBounty;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Medical;
using Content.Server.Power.Components;
using Content.Shared._Pirate.Atmos;
using Content.Shared._Pirate.MedicalBounty;
using Content.Shared._Pirate.Towing;
using Content.Shared._Shitmed.Medical.Surgery.Traumas;
using Content.Shared._Shitmed.Medical.Surgery.Traumas.Systems;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared.Administration.Systems;
using Content.Shared.Atmos.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Construction;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.FixedPoint;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Physics;
using Content.Shared.Stacks;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.IoC;
using Robust.Shared.Localization;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Activities;

[TestFixture]
public sealed class RescueActivitiesTest
{
    public sealed class PatientInjuryListener : TestListenerSystem<BeforeDamageChangedEvent>
    {
        [Dependency] private readonly SharedBodySystem _body = default!;
        [Dependency] private readonly TraumaSystem _trauma = default!;

        protected override void OnDirectedEvent(Entity<TestListenerComponent> ent, ref BeforeDamageChangedEvent args)
        {
            if (!HasComp<MedicalBountyComponent>(ent.Owner) || Count(ent.Owner) != 0)
                return;

            // Force the rare dismemberment roll while the real profile damage is being applied.
            base.OnDirectedEvent(ent, ref args);
            var hand = _body.GetBodyChildrenOfType(ent.Owner, BodyPartType.Hand, symmetry: BodyPartSymmetry.Left)
                .Single();
            var woundable = Comp<WoundableComponent>(hand.Id);
            var severity = FixedPoint2.New(50);
            var fracture = new BeforeTraumaInducedEvent(severity, woundable.Bone.ContainedEntities.Single(), TraumaSystem.BoneDamage);
            RaiseLocalEvent(hand.Id, ref fracture);
            Assert.That(fracture.Cancelled, Is.False);

            var dismemberment = new BeforeTraumaInducedEvent(severity, woundable.ParentWoundable!.Value, TraumaSystem.Dismemberment);
            RaiseLocalEvent(hand.Id, ref dismemberment);
            Assert.That(dismemberment.Cancelled, Is.True);

            // TryInflictTrauma now reports cancellation even when the host wound was created.
            Assert.That(_trauma.TryInflictTrauma((hand.Id, woundable), TraumaSystem.Dismemberment, severity), Is.False);
            Assert.That(hand.Component.Body, Is.EqualTo(ent.Owner));
        }
    }

    [Test]
    public async Task InitialInjuriesKeepTheHandAttachedUntilThePodIsDeleted()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var patient = em.CreateEntityUninitialized("SpawnRandomHumanoidCorpseMedicalBounty", map.GridCoords);
            em.GetComponent<MedicalBountyComponent>(patient).Bounty = "MildBruteMix";
            em.EnsureComponent<TestListenerComponent>(patient);
            em.InitializeAndStartEntity(patient);
            Assert.That(server.System<PatientInjuryListener>().Count(patient), Is.EqualTo(1));

            var hand = server.System<SharedBodySystem>()
                .GetBodyChildrenOfType(patient, BodyPartType.Hand, symmetry: BodyPartSymmetry.Left).Single();
            var parent = em.GetComponent<WoundableComponent>(hand.Id).ParentWoundable!.Value;
            var later = new BeforeTraumaInducedEvent(FixedPoint2.New(50), parent, TraumaSystem.Dismemberment);
            em.EventBus.RaiseLocalEvent(hand.Id, ref later);
            Assert.That(later.Cancelled, Is.False);

            var pod = em.SpawnAttachedTo("MedicalPod", map.GridCoords);
            var containers = server.System<SharedContainerSystem>();
            Assert.That(containers.Insert(patient, containers.GetContainer(pod, "entity_storage")), Is.True);
            em.DeleteEntity(pod);
            Assert.That(em.EntityExists(patient), Is.False);
            Assert.That(em.EntityExists(hand.Id), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryMedicalProfileProducesAnInjuredPatientWithAFixedContract()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var profiles = server.ProtoMan.EnumeratePrototypes<MedicalBountyPrototype>().ToArray();
            Assert.That(profiles, Is.Not.Empty);
            foreach (var profile in profiles)
            {
                var patient = em.CreateEntityUninitialized("SpawnRandomHumanoidCorpseMedicalBounty", map.GridCoords);
                var contract = em.GetComponent<MedicalBountyComponent>(patient);
                contract.Bounty = profile.ID;
                em.InitializeAndStartEntity(patient);
                Assert.That(server.System<MobStateSystem>().IsDead(patient), Is.True, profile.ID);
                Assert.That(em.GetComponent<DamageableComponent>(patient).TotalDamage.Float(), Is.Positive, profile.ID);
                Assert.That(contract.MaxBountyValue, Is.GreaterThan(profile.BaseReward), profile.ID);
                em.DeleteEntity(patient);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PodContainsOnePatientAndOnlyPaysOnceAfterRevival()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var containers = server.System<SharedContainerSystem>();
            var contracts = server.System<MedicalBountySystem>();
            var mobs = server.System<MobStateSystem>();
            var pod = em.SpawnAttachedTo("MedicalPodFilled", map.GridCoords);
            var slot = containers.GetContainer(pod, "entity_storage");
            var patient = slot.ContainedEntities.Single();
            var contract = em.GetComponent<MedicalBountyComponent>(patient);
            Assert.That(contract.MaxBountyValue, Is.GreaterThan(0));
            Assert.That(mobs.IsDead(patient), Is.True);
            Assert.That(containers.Remove(patient, slot), Is.True);
            em.DeleteEntity(pod);

            var unit = em.SpawnAttachedTo("MachineMedicalBountyRedemption", map.GridCoords);
            var machine = em.GetComponent<MedicalBountyRedemptionComponent>(unit);
            var destination = containers.GetContainer(unit, machine.BodyContainer);
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new Vector2(0.75f, 0)));
            Assert.That(containers.CanInsert(user, destination), Is.False);
            Assert.That(containers.Insert(patient, destination), Is.True);
            Assert.That(contracts.GetQuote((unit, machine), out _).BountyStatus,
                Is.EqualTo(MedicalBountyRedemptionStatus.NotAlive));
            em.EventBus.RaiseLocalEvent(unit, new MachineDeconstructedEvent());
            Assert.That(destination.ContainedEntities, Is.Empty);
            Assert.That(em.EntityExists(patient), Is.True);

            // Isolate defibrillation from the randomized trauma, blood loss and toxins.
            server.System<RejuvenateSystem>().PerformRejuvenate(patient);
            mobs.ChangeMobState(patient, MobState.Dead);
            var defib = em.SpawnAttachedTo("DefibrillatorOneHandedUnpowered", map.GridCoords);
            Assert.That(server.System<ItemToggleSystem>().TryActivate(defib, user), Is.True);
            server.System<DefibrillatorSystem>().Zap(defib, patient, user);
            Assert.That(mobs.IsDead(patient), Is.False);
            server.System<RejuvenateSystem>().PerformRejuvenate(patient);
            Assert.That(mobs.IsAlive(patient), Is.True);
            Assert.That(containers.Insert(patient, destination), Is.True);
            var full = contracts.GetQuote((unit, machine), out _);
            Assert.That(full.BountyStatus, Is.EqualTo(MedicalBountyRedemptionStatus.Valid));
            Assert.That(full.BountyValue, Is.EqualTo(contract.MaxBountyValue));

            var damage = new DamageSpecifier();
            damage.DamageDict["Poison"] = 4;
            server.System<DamageableSystem>().SetDamage(patient, damage);
            var partial = contracts.GetQuote((unit, machine), out _);
            Assert.That(partial.BountyValue, Is.InRange(1, full.BountyValue - 1));

            em.RemoveComponent<ApcPowerReceiverComponent>(unit);
            var ui = server.System<SharedUserInterfaceSystem>();
            const MedicalBountyRedemptionUiKey key = MedicalBountyRedemptionUiKey.Key;
            ui.OpenUi(unit, key, user);
            void Redeem() => em.EventBus.RaiseLocalEvent(unit, new RedeemMedicalBountyMessage { Actor = user, UiKey = key });
            Redeem();
            Assert.That(contract.Redeemed, Is.True);
            Redeem();
            var cash = server.System<SharedHandsSystem>().EnumerateHeld(user).Single();
            Assert.That(server.System<SharedStackSystem>().GetCount(cash), Is.EqualTo(partial.BountyValue));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PattingConsumesOneStackPerCooldownAndBurnsTheHelper()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var helper = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var patient = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var flames = em.GetComponent<FlammableComponent>(patient);
            var fire = server.System<FlammableSystem>();
            var damage = em.GetComponent<DamageableComponent>(helper);
            var patter = em.GetComponent<FirePatterComponent>(helper);
            void Pat() => em.EventBus.RaiseLocalEvent(patient, new InteractHandEvent(helper, patient));

            Pat();
            Assert.That(damage.TotalDamage.Float(), Is.Zero);
            fire.SetFireStacks(patient, 2, flames, ignite: true);
            em.EventBus.RaiseLocalEvent(patient, new InteractHandEvent(patient, patient));
            Assert.That(flames.FireStacks, Is.EqualTo(2));
            Pat();
            var first = damage.TotalDamage;
            Assert.That(first.Float(), Is.GreaterThan(0));
            Assert.That(flames.FireStacks, Is.EqualTo(1));
            Pat();
            Assert.That(damage.TotalDamage, Is.EqualTo(first));
            Assert.That(flames.FireStacks, Is.EqualTo(1));
            patter.NextPat = TimeSpan.Zero;
            Pat();
            Assert.That(flames.OnFire, Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ColdplateStopsAtFreezingAndNeverWarmsColderSamples()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        Solution sample = default!;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var plate = em.SpawnAttachedTo("ChemistryColdplate", map.GridCoords);
            em.RemoveComponent<ApcPowerReceiverComponent>(plate);
            var beaker = em.SpawnAttachedTo("Beaker", em.GetComponent<TransformComponent>(plate).Coordinates);
            Assert.That(server.System<SharedSolutionContainerSystem>()
                .TryGetSolution(beaker, "beaker", out _, out var solution), Is.True);
            sample = solution!;
            sample.AddReagent("Water", 1);
            sample.Temperature = 274;
        });
        await pair.RunSeconds(0.6f);
        await server.WaitAssertion(() =>
        {
            Assert.That(sample.Temperature, Is.EqualTo(273.15f).Within(0.001f));
            sample.Temperature = 250;
        });
        await pair.RunSeconds(0.3f);
        await server.WaitAssertion(() => Assert.That(sample.Temperature, Is.EqualTo(250)));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LavabikeHitchConnectsCargoAndCleansUpWhenCargoIsDeleted()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid user = default;
        EntityUid bike = default;
        EntityUid crate = default;
        await server.WaitAssertion(() =>
        {
            var maps = server.System<SharedMapSystem>();
            maps.SetTile(map.Grid, new Vector2i(-1, 0), map.Tile.Tile);
            maps.SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var center = map.GridCoords.Offset(new Vector2(0.5f, 0.5f));
            user = em.SpawnAttachedTo("MobHuman", center);
            bike = em.SpawnAttachedTo("ADTVehicleLavabike", center.Offset(new Vector2(0.9f, 0)));
            crate = em.SpawnAttachedTo("CrateGeneric", center.Offset(new Vector2(-0.9f, 0)));
            var deploy = server.System<SharedVerbSystem>().GetLocalVerbs(bike, user, typeof(AlternativeVerb))
                .Single(v => v.Text == Loc.GetString("towing-hitch-deploy"));
            deploy.Act!();
        });
        await pair.RunSeconds(2.5f);
        await server.WaitAssertion(() =>
        {
            var hook = server.System<SharedHandsSystem>().EnumerateHeld(user).Single();
            Assert.That(em.GetComponent<TowingRopeComponent>(hook).FirstEnd, Is.EqualTo(bike));
            Assert.That(server.System<SharedVerbSystem>().GetLocalVerbs(user, user, typeof(UtilityVerb))
                .Any(v => v.Text == Loc.GetString("towing-rope-tie")), Is.False);
            var tie = server.System<SharedVerbSystem>().GetLocalVerbs(crate, user, typeof(UtilityVerb))
                .Single(v => v.Text == Loc.GetString("towing-rope-tie"));
            tie.Act!();
        });
        await pair.RunSeconds(2.5f);
        await server.WaitAssertion(() =>
        {
            var joint = em.GetComponent<TiedComponent>(crate);
            Assert.That(joint.AttachedTo, Is.EqualTo(bike));
            Assert.That(em.GetComponent<TiedComponent>(bike).Joint, Is.SameAs(joint.Joint));
            Assert.That(em.GetComponent<JointVisualsComponent>(crate).Target, Is.EqualTo(bike));
            em.DeleteEntity(crate);
            Assert.That(em.HasComponent<TiedComponent>(bike), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
