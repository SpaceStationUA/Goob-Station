using System.Linq;
using Content.Pirate.Server.Traits.Vampirism.Components;
using Content.Pirate.Server.Traits.Vampirism.Systems;
using Content.Shared.FixedPoint;
using Content.Shared._Shitmed.Damage;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Components;
using Content.Shared._Shitmed.Medical.Surgery.Wounds.Systems;
using Content.Shared._Shitmed.Targeting;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Prototypes;
using Content.Shared.Damage.Systems;
using Content.Shared.DoAfter;
using Content.Shared.Medical;
using Content.Shared.Stacks;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.Damage;

[TestFixture]
public sealed class BodyDamageIntegrationTest
{
    [Test]
    public async Task BodyTraversalKeepsSubtreeOrderAndSkipsDetachedParts()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnEntity("MobHuman", map.GridCoords);
            var body = server.System<SharedBodySystem>();
            var leg = body.GetBodyChildrenOfType(mob, BodyPartType.Leg, symmetry: BodyPartSymmetry.Right).Single().Id;
            var foot = body.GetBodyChildrenOfType(mob, BodyPartType.Foot, symmetry: BodyPartSymmetry.Right).Single().Id;
            var parts = body.GetBodyChildren(mob).Select(part => part.Id);
            var original = parts.ToList();
            Assert.That(original, Is.Unique);
            Assert.That(original[original.IndexOf(leg) + 1], Is.EqualTo(foot));
            Assert.That(body.GetBodyPartChildren(leg).Select(part => part.Id), Is.EqualTo(new[] { leg, foot }));
            Assert.That(body.GetBodyPartChildren(foot).Single().Id, Is.EqualTo(foot));

            Assert.That(body.TryDetachPart(leg), Is.True);
            Assert.That(parts, Is.EqualTo(original.Where(id => id != leg && id != foot)));
            em.DeleteEntity(leg);
            em.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShadowkinPassiveHealingUpdatesBodyDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnEntity("MobShadowkin", MapCoordinates.Nullspace);
            var body = server.System<SharedBodySystem>();
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().ChangeDamage(chest, new DamageSpecifier(blunt, 5), ignoreResistances: true);

            // The normal 0.1 heal is smaller than one hundredth per part on an eleven-part body.
            var passive = em.GetComponent<PassiveDamageComponent>(mob);
            for (var i = 0; i < 2; i++)
            {
                passive.NextDamage = TimeSpan.Zero;
                server.System<PassiveDamageSystem>().Update(0f);
            }

            var remaining = em.GetComponent<DamageableComponent>(chest).TotalDamage;
            Assert.That(remaining, Is.LessThan(FixedPoint2.New(5)));
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(remaining));
            em.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ShadowkinPassiveHealingSpendsEachShareOnResidualWoundsOnlyOnce()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnEntity("MobShadowkin", MapCoordinates.Nullspace);
            var wounds = server.System<WoundSystem>();
            var body = server.System<SharedBodySystem>();
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var head = body.GetBodyChildrenOfType(mob, BodyPartType.Head).Single().Id;
            var damage = server.System<DamageableSystem>();
            var cold = server.ProtoMan.Index<DamageTypePrototype>("Cold");

            // Shadowkin split healing only among damaged organic parts. The chest also has a residual wound.
            Assert.That(wounds.TryInduceWound(chest, "Cold", FixedPoint2.New(2), out _), Is.True);
            damage.ChangeDamage(chest, new DamageSpecifier(cold, FixedPoint2.FromCents(1)), ignoreResistances: true);
            damage.ChangeDamage(head, new DamageSpecifier(cold, 1), ignoreResistances: true);
            var chestBefore = wounds.GetWoundableSeverityPoint(chest);
            var headBefore = wounds.GetWoundableSeverityPoint(head);

            em.GetComponent<PassiveDamageComponent>(mob).NextDamage = TimeSpan.Zero;
            server.System<PassiveDamageSystem>().Update(0f);

            // The chest used all 0.05 even though it only had 0.01 stored. The head must not get the extra 0.04.
            Assert.That(chestBefore - wounds.GetWoundableSeverityPoint(chest), Is.EqualTo(FixedPoint2.FromCents(5)));
            Assert.That(headBefore - wounds.GetWoundableSeverityPoint(head), Is.EqualTo(FixedPoint2.FromCents(5)));
            Assert.That(em.GetComponent<DamageableComponent>(chest).TotalDamage, Is.EqualTo(FixedPoint2.Zero));
            em.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TopicalsChargeOnlyEffectiveTreatmentOnABleedingLimb()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var body = server.System<SharedBodySystem>();
            var wounds = server.System<WoundSystem>();
            var stacks = server.System<SharedStackSystem>();
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var head = body.GetBodyChildrenOfType(mob, BodyPartType.Head).Single().Id;
            em.GetComponent<TargetingComponent>(mob).Target = TargetBodyPart.Chest;

            // All three wounds have zero stored damage. Only the cut is bleeding.
            Assert.That(wounds.TryInduceWound(chest, "Slash", FixedPoint2.New(2), out var cut), Is.True);
            var cutId = cut!.Value.Owner;
            Assert.That(wounds.CanHealWound(cutId), Is.False);
            Assert.That(wounds.TryInduceWound(chest, "Cold", FixedPoint2.New(6), out _), Is.True);
            Assert.That(wounds.TryInduceWound(head, "Cold", FixedPoint2.New(6), out _), Is.True);
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.Zero));

            Treat("Brutepack", 0);
            Assert.That(wounds.GetWoundableSeverityPoint(chest), Is.EqualTo(FixedPoint2.New(8)));

            // Ointment treats six points on the chest and has only four left for the head.
            Treat("Ointment", 1);
            Assert.That(wounds.GetWoundableSeverityPoint(chest), Is.EqualTo(FixedPoint2.New(2)));
            Assert.That(wounds.GetWoundableSeverityPoint(head), Is.EqualTo(FixedPoint2.New(2)));
            Assert.That(wounds.CanHealWound(cutId), Is.False);
            em.DeleteEntity(mob);

            void Treat(string prototype, int doses)
            {
                var item = em.SpawnAttachedTo(prototype, map.GridCoords);
                var initial = stacks.GetCount(item);
                var action = new DoAfterArgs(em, mob, TimeSpan.Zero, new HealingDoAfterEvent(), mob, target: mob, used: item);
                Assert.That(server.System<SharedDoAfterSystem>().TryStartDoAfter(action), Is.True);
                Assert.That(stacks.GetCount(item), Is.EqualTo(initial - doses));
                em.DeleteEntity(item);
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BloodSuckingUpdatesBodyDamageOnTheSameSip()
    {
        await using var pair = await PoolManager.GetServerClient();
        var map = await pair.CreateTestMap();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var mob = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var victim = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var body = server.System<SharedBodySystem>();
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            server.System<DamageableSystem>().ChangeDamage(chest, new DamageSpecifier(blunt, 5), ignoreResistances: true);

            em.EnsureComponent<BloodSuckerComponent>(mob).Delay = TimeSpan.Zero;
            server.System<BloodSuckerSystem>().StartSuccDoAfter(mob, victim);

            var remaining = em.GetComponent<DamageableComponent>(chest).TotalDamage;
            Assert.That(remaining, Is.LessThan(FixedPoint2.New(5)));
            Assert.That(em.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(remaining));
            em.DeleteEntity(victim);
            em.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LimbIntegrityCapIsSharedAcrossDamageTypes()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var heat = server.ProtoMan.Index<DamageTypePrototype>("Heat");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var woundable = entMan.GetComponent<WoundableComponent>(chest);
            woundable.AllowWounds = false;
            woundable.IntegrityCap = FixedPoint2.New(60);

            damageable.ChangeDamage(chest, new DamageSpecifier(blunt, 40), ignoreResistances: true);
            var applied = damageable.ChangeDamage(chest, new DamageSpecifier(heat, 40), ignoreResistances: true);
            Assert.That(applied.DamageDict[heat.ID], Is.EqualTo(FixedPoint2.New(20)));
            Assert.That(entMan.GetComponent<DamageableComponent>(chest).TotalDamage, Is.EqualTo(FixedPoint2.New(60)));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.New(60)));

            // A capped limb must reject other damage types, while healing releases the shared budget.
            Assert.That(damageable.ChangeDamage(chest,
                new DamageSpecifier(blunt, 10) + new DamageSpecifier(heat, 10),
                ignoreResistances: true).Empty, Is.True);
            applied = damageable.ChangeDamage(chest,
                new DamageSpecifier(blunt, -10) + new DamageSpecifier(heat, 10),
                ignoreResistances: true);
            Assert.That(applied.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(-10)));
            Assert.That(applied.DamageDict[heat.ID], Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(entMan.GetComponent<DamageableComponent>(chest).Damage.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(30)));
            Assert.That(entMan.GetComponent<DamageableComponent>(chest).Damage.DamageDict[heat.ID], Is.EqualTo(FixedPoint2.New(30)));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.New(60)));

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task HealingResidualWoundsWithNoStoredDamage()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var wounds = server.System<WoundSystem>();
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var chest = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;

            // Fractures can leave wounds behind after healing has already cleared stored damage.
            Assert.That(wounds.TryInduceWound(chest, blunt.ID, FixedPoint2.New(20), out _), Is.True);
            Assert.That(wounds.TryHaltAllBleeding(chest), Is.True);
            Assert.That(wounds.GetWoundableWounds(chest).All(wound => wounds.CanHealWound(wound)), Is.True);
            var severity = wounds.GetWoundableSeverityPoint(chest);
            Assert.That(severity, Is.GreaterThan(FixedPoint2.Zero));
            Assert.That(entMan.GetComponent<DamageableComponent>(chest).TotalDamage, Is.EqualTo(FixedPoint2.Zero));

            var applied = damageable.ChangeDamage(chest, new DamageSpecifier(blunt, -5), ignoreResistances: true);
            Assert.That(applied.Empty, Is.True);
            Assert.That(wounds.GetWoundableSeverityPoint(chest), Is.LessThan(severity));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.Zero));

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(TargetBodyPart.Vital)]
    [TestCase(TargetBodyPart.Hands)]
    [TestCase(TargetBodyPart.Legs)]
    public async Task CompositeTargetsExcludeOtherBodyParts(TargetBodyPart target)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var parts = body.GetBodyChildrenWithComponent<DamageableComponent>(mob).ToList();

            var applied = damageable.ChangeDamage(mob,
                new DamageSpecifier(blunt, 12),
                ignoreResistances: true,
                targetPart: target,
                canMiss: false);

            Assert.That(applied.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(12)));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage, Is.EqualTo(FixedPoint2.New(12)));

            foreach (var (_, part, damage) in parts)
            {
                var expected = target switch
                {
                    TargetBodyPart.Vital => part.PartType is BodyPartType.Head or BodyPartType.Chest or BodyPartType.Groin ? 4 : 0,
                    TargetBodyPart.Hands => part.PartType == BodyPartType.Hand ? 6 : 0,
                    TargetBodyPart.Legs => part.PartType == BodyPartType.Leg ? 6 : 0,
                    _ => throw new ArgumentOutOfRangeException(nameof(target)),
                };
                Assert.That(damage.Damage.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(expected)),
                    $"Unexpected damage to {part.PartType} when targeting {target}.");
            }

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(SplitDamageBehavior.None, 22, 22, 242)]
    [TestCase(SplitDamageBehavior.Split, 2, 2, 22)]
    [TestCase(SplitDamageBehavior.SplitExplosion, 2, 3, 25)]
    public async Task BodyDamageSplitPreservesAmounts(
        SplitDamageBehavior split, int limbDamage, int vitalDamage, int totalDamage)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);

            var applied = damageable.ChangeDamage(mob,
                new DamageSpecifier(blunt, 22),
                ignoreResistances: true,
                targetPart: TargetBodyPart.All,
                splitDamage: split,
                canMiss: false);

            Assert.That(applied.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(totalDamage)));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage,
                Is.EqualTo(FixedPoint2.New(totalDamage)));

            foreach (var (_, part, damage) in body.GetBodyChildrenWithComponent<DamageableComponent>(mob))
            {
                var expected = part.PartType is BodyPartType.Head or BodyPartType.Chest or BodyPartType.Groin
                    ? vitalDamage
                    : limbDamage;
                Assert.That(damage.Damage.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(expected)),
                    $"Unexpected damage to {part.PartType} with {split}.");
            }

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SplitHealingReachesLastDamagedLimb()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);

            // RightFoot is visited last when distributing damage across TargetBodyPart.All.
            damageable.ChangeDamage(mob,
                new DamageSpecifier(blunt, 44),
                ignoreResistances: true,
                targetPart: TargetBodyPart.RightFoot,
                canMiss: false);

            var applied = damageable.ChangeDamage(mob,
                new DamageSpecifier(blunt, -22),
                ignoreResistances: true,
                targetPart: TargetBodyPart.All,
                splitDamage: SplitDamageBehavior.Split,
                canMiss: false);

            Assert.That(applied.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(-22)));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage,
                Is.EqualTo(FixedPoint2.New(22)));

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }

    [TestCase(SplitDamageBehavior.SplitEnsureAll, true)]
    [TestCase(SplitDamageBehavior.SplitEnsureAll, false)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllDamaged, true)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllDamaged, false)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllOrganic, true)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllOrganic, false)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllDamagedAndOrganic, true)]
    [TestCase(SplitDamageBehavior.SplitEnsureAllDamagedAndOrganic, false)]
    public async Task HealingConservesEachDamageType(SplitDamageBehavior split, bool singleDamagedPart)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var entMan = server.EntMan;
            var body = server.System<SharedBodySystem>();
            var damageable = server.System<DamageableSystem>();
            var blunt = server.ProtoMan.Index<DamageTypePrototype>("Blunt");
            var heat = server.ProtoMan.Index<DamageTypePrototype>("Heat");
            var mob = entMan.SpawnEntity("MobHuman", MapCoordinates.Nullspace);
            var lightlyDamagedPart = body.GetBodyChildrenOfType(mob, BodyPartType.Chest).Single().Id;
            var bluntPart = body.GetBodyChildrenOfType(mob, BodyPartType.Groin).Single().Id;
            var heatPart = singleDamagedPart ? bluntPart : body.GetBodyChildrenOfType(mob, BodyPartType.Head).Single().Id;

            // Separate damaged parts also exercise surplus healing and parts healthy in only one damage type.
            if (!singleDamagedPart)
                damageable.ChangeDamage(lightlyDamagedPart, new DamageSpecifier(blunt, 1), ignoreResistances: true);
            damageable.ChangeDamage(bluntPart, new DamageSpecifier(blunt, 20), ignoreResistances: true);
            damageable.ChangeDamage(heatPart, new DamageSpecifier(heat, 20), ignoreResistances: true);

            var applied = damageable.ChangeDamage(mob,
                new DamageSpecifier(blunt, -10) + new DamageSpecifier(heat, -10),
                ignoreResistances: true,
                targetPart: TargetBodyPart.All,
                splitDamage: split,
                canMiss: false);

            Assert.That(applied.DamageDict[blunt.ID], Is.EqualTo(FixedPoint2.New(-10)));
            Assert.That(applied.DamageDict[heat.ID], Is.EqualTo(FixedPoint2.New(-10)));
            Assert.That(entMan.GetComponent<DamageableComponent>(bluntPart).Damage.DamageDict[blunt.ID],
                Is.EqualTo(FixedPoint2.New(singleDamagedPart ? 10 : 11)));
            Assert.That(entMan.GetComponent<DamageableComponent>(heatPart).Damage.DamageDict[heat.ID],
                Is.EqualTo(FixedPoint2.New(10)));
            Assert.That(entMan.GetComponent<DamageableComponent>(lightlyDamagedPart).TotalDamage, Is.EqualTo(FixedPoint2.Zero));
            Assert.That(entMan.GetComponent<DamageableComponent>(mob).TotalDamage,
                Is.EqualTo(FixedPoint2.New(singleDamagedPart ? 20 : 21)));

            entMan.DeleteEntity(mob);
        });

        await pair.CleanReturnAsync();
    }
}
