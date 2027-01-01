// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using Content.Shared._Pirate.Body.Chips;
using Content.Shared._Pirate.Knowledge;
using Content.Shared._Pirate.Roles;
using Content.Shared._Shitmed.ItemSwitch.Components;
using Content.Shared.Contraband;
using Content.Shared.Roles;
using Content.Shared.Store;
using Content.Shared.Store.Components;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.Markdown.Mapping;
using Robust.Shared.Serialization.Markdown.Sequence;
using Robust.Shared.Serialization.Markdown.Value;
using Robust.UnitTesting;

namespace Content.IntegrationTests.Tests._Pirate.Knowledge;

[TestFixture]
public sealed class SkillChipPrototypeIntegrityTest
{
    private static readonly (string Job, string[] Chips)[] ExpectedJobChips =
    [
        ("Captain", ["SkillChipEchelonEducationPilot", "SkillChipLaser", "SkillChipLongBlade"]),
        ("HeadOfPersonnel", ["SkillChipEchelonEducationPilot", "SkillChipLaser"]),
        ("Quartermaster", ["SkillChipEchelonEducationPilot", "SkillChipUnarmed", "SkillChipMining"]),
        ("CargoTechnician", ["SkillChipEducationPilot"]),
        ("Bitrunner", ["SkillChipEducationPilot"]),
        ("SalvageSpecialist", ["SkillChipCombatEducationPilot", "SkillChipMining", "SkillChipCloseQuarters"]),
        ("ChiefEngineer", ["SkillChipEchelonEducationPilot", "SkillChipDatabase", "SkillChipChiefEngineer"]),
        ("StationEngineer", ["SkillChipEducationPilot", "SkillChipDatabase", "SkillChipTool"]),
        ("AtmosphericTechnician", ["SkillChipEducationPilot", "SkillChipDatabase", "SkillChipBludgeon"]),
        ("TechnicalAssistant", ["SkillChipEducation", "SkillChipDatabaseBasic"]),
        ("ChiefMedicalOfficer", ["SkillChipCMO", "SkillChipPistol", "SkillChipEchelonEducationPilot"]),
        ("MedicalDoctor", ["SkillChipDoctor", "SkillChipEducation", "SkillChipSurgeon"]),
        ("Surgeon", ["SkillChipDoctor", "SkillChipEducation", "SkillChipSurgeon"]),
        ("MedicalIntern", ["SkillChipDoctor", "SkillChipEducation", "SkillChipSurgeon"]),
        ("Paramedic", ["SkillChipDoctor", "SkillChipEducationPilot", "SkillChipSurgeon"]),
        ("Chemist", ["SkillChipEducation", "SkillChipChemist"]),
        ("Psychologist", ["SkillChipEducation", "SkillChipDoctor"]),
        ("Virologist", ["SkillChipEducation", "SkillChipDoctor"]),
        ("ResearchDirector", ["SkillChipEchelonEducationPilot"]),
        ("Scientist", ["SkillChipEducation", "SkillChipDatabase"]),
        ("Geneticist", ["SkillChipEducation"]), // Pirate: genetics now provides the donor job.
        ("ResearchAssistant", ["SkillChipEducation", "SkillChipDatabaseBasic"]),
        ("Roboticist", ["SkillChipEducation", "SkillChipDatabase"]),
        ("HeadOfSecurity", ["SkillChipSecurityEducationPilot", "SkillChipCombatHOS"]),
        ("Warden", ["SkillChipSecurityEducationPilot", "SkillChipWarden"]),
        ("WardenHelper", ["SkillChipSecurityEducation", "SkillChipWarden"]),
        ("Pilot", ["SkillChipSecurityEducationPilot", "SkillChipSecurityOfficer"]),
        ("SecurityOfficer", ["SkillChipSecurityEducation", "SkillChipSecurityOfficer"]),
        ("SecurityCadet", ["SkillChipSecurityEducation", "SkillChipSecurityCadet"]),
        ("Detective", ["SkillChipSecurityEducation", "SkillChipDetective"]),
        ("Brigmedic", ["SkillChipCombatEducation", "SkillChipDoctor", "SkillChipSurgeon"]),
        ("SecurityClown", ["SkillChipCombatEducation", "SkillChipClown", "SkillChipUnarmed"]),
        ("Passenger", ["SkillChipTiderDampener", "SkillChipEducation"]),
        ("Bartender", ["SkillChipEducation", "SkillChipShotgun", "SkillChipService"]),
        ("Botanist", ["SkillChipEducation", "SkillChipStoner", "SkillChipService"]),
        ("Chaplain", ["SkillChipEducation", "SkillChipCloseQuarters", "SkillChipMagLit"]),
        ("Chef", ["SkillChipEducation", "SkillChipShortBlade", "SkillChipService"]),
        ("Clown", ["SkillChipEducation", "SkillChipNonLethal", "SkillChipClown"]),
        ("Janitor", ["SkillChipEducation", "SkillChipJanitor", "SkillChipThrowing"]),
        ("Lawyer", ["SkillChipEducation"]),
        ("Magistrate", ["SkillChipEducation"]),
        ("Librarian", ["SkillChipGunsmith"]),
        ("Mime", ["SkillChipEducation"]),
        ("Musician", ["SkillChipEducation"]),
        ("ServiceWorker", ["SkillChipEducation", "SkillChipService"]),
        ("Reporter", ["SkillChipEducation"]),
        ("RadioHost", ["SkillChipEducation"]),
        ("NanotrasenRepresentative", ["SkillChipEchelonEducationPilot", "SkillChipLaser"]),
        ("CentralCommandOfficial", ["SkillChipERT"]),
        ("CBURN", ["SkillChipERT"]),
        ("ERTLeader", ["SkillChipERT"]),
        ("ERTChaplain", ["SkillChipERT"]),
        ("ERTEngineer", ["SkillChipERT", "SkillChipDatabase"]),
        ("ERTSecurity", ["SkillChipERT"]),
        ("ERTMedical", ["SkillChipERT", "SkillChipCMO"]),
        ("ERTJanitor", ["SkillChipERT"]),
        ("DeathSquad", ["SkillChipDeathSquad"]),
        ("CaptainInterdyne", ["SkillChipEchelonEducation", "SkillChipPistol", "SkillChipSurgeon"]),
        ("InterdyneDeputy", ["SkillChipEchelonEducation", "SkillChipPistol"]),
        ("InterdyneSecure", ["SkillChipCombatEducation", "SkillChipRifle", "SkillChipNonLethal"]),
        ("InterdyneMed", ["SkillChipDoctor", "SkillChipEducation", "SkillChipSurgeon"]),
        ("InterdyneEngineer", ["SkillChipEducation", "SkillChipDatabase", "SkillChipTool"]),
        ("Interdyne", ["SkillChipEducation", "SkillChipDatabase"]),
        ("InterdynePilot", ["SkillChipEducationPilot", "SkillChipPistol"]),
        ("InterdyneService", ["SkillChipEducation", "SkillChipShortBlade"]),
        ("InterdyneShaftMiners", ["SkillChipCombatEducation", "SkillChipMining", "SkillChipShortBlade"]),
        ("SquidGameGuardCircle", ["SkillChipCombatEducation", "SkillChipPistol", "SkillChipNonLethal"]),
        ("SquidGameGuardTriangle", ["SkillChipCombatEducation", "SkillChipPistol", "SkillChipNonLethal"]),
        ("SquidGameGuardSquare", ["SkillChipCombatEducation", "SkillChipPistol", "SkillChipNonLethal"]),
        ("SquidGameGuardUwU", ["SkillChipCombatEducation", "SkillChipPistol", "SkillChipNonLethal"]),
        ("SquidGamePlayer", ["SkillChipTiderDampener", "SkillChipEducation"]),
        ("NavyOfficer", ["SkillChipERT"]),
        ("NavyCaptain", ["SkillChipERT"]),
        ("SpecialOperationsOfficer", ["SkillChipERT"]),
        ("MercenaryCaptain", ["SkillChipFreelancer"]),
        ("SyndicateHighCommander", ["SkillChipERT"]),
        ("HecuOperative", ["SkillChipERT"]),
        ("NavyOfficerUndercover", ["SkillChipEchelonEducation"]),
        ("Diplomat", ["SkillChipEchelonEducation"]),
        ("Inspector", ["SkillChipEchelonEducation"]),
        ("OuterCommander", ["SkillChipEchelonEducation"]),
        ("GovernmentMan", ["SkillChipEchelonEducation"]),
        ("Conquest", ["SkillChipEducation"]),
        ("BlueshieldOfficer", ["SkillChipSecurityEducationPilot", "SkillChipBlueshield", "SkillChipFieldMedicine"]),
        ("SecurityInstructor", ["SkillChipSecurityEducation", "SkillChipSecurityInstructor"]),
        ("ShaftMiner", ["SkillChipCombatEducationPilot", "SkillChipMining", "SkillChipShortBlade"]),
        ("ForensicMantis", ["SkillChipEducation", "SkillChipDatabase", "SkillChipCloseQuarters"]),
        ("AdministrativeAssistant", ["SkillChipEchelonEducation", "SkillChipService"]),
        ("NanotrasenCareerTrainer", ["SkillChipEducation"]),
        ("CommandMaid", ["SkillChipEducation"]),
        ("PartyMaker", ["SkillChipEducation"]),
        ("Visitor", ["SkillChipTiderDampener", "SkillChipEducation"]),
    ];

    private static readonly string[] ExpectedChips =
    [
        "SkillChipHeavy", "SkillChipLaser", "SkillChipMarksmanship", "SkillChipMining",
        "SkillChipTool", "SkillChipChiefEngineer", "SkillChipPistol", "SkillChipRifle", "SkillChipSMG", "SkillChipShotgun",
        "SkillChipSniper", "SkillChipEnergy", "SkillChipBludgeon", "SkillChipShortBlade",
        "SkillChipSidearms", "SkillChipSidearmsAdvanced", "SkillChipSecurityInstructor",
        "SkillChipSecurityCadet", "SkillChipDetective",
        "SkillChipSecurityOfficer", "SkillChipWarden", "SkillChipBlueshield",
        "SkillChipLongBlade", "SkillChipNonLethal", "SkillChipPolearm", "SkillChipUnarmed",
        "SkillChipShield", "SkillChipCombatHOS", "SkillChipCloseQuarters",
        "SkillChipArmorsmithing", "SkillChipArmorsmithing2", "SkillChipWeaponsmithing",
        "SkillChipWeaponsmithing2", "SkillChipBlacksmith", "SkillChipBlacksmith2",
        "SkillChipWoodworker", "SkillChipWoodworker2", "SkillChipGunsmith", "SkillChipGunsmith2",
        "SkillChipMechanic", "SkillChipMechanic2", "SkillChipElectronics", "SkillChipElectronics2",
        "SkillChipTailor", "SkillChipTailor2", "SkillChipStoner", "SkillChipService", "SkillChipDatabase",
        "SkillChipDatabaseBasic", "SkillChipFieldMedicine",
        "SkillChipEducation", "SkillChipCombatEducation", "SkillChipEchelonEducation",
        "SkillChipEducationPilot", "SkillChipCombatEducationPilot", "SkillChipEchelonEducationPilot",
        "SkillChipSecurityEducation", "SkillChipSecurityEducationPilot",
        "SkillChipMagLit", "SkillChipJanitor", "SkillChipClown", "SkillChipDoctor",
        "SkillChipChemist", "SkillChipSurgeon", "SkillChipCMO",
        "SkillChipMagicalDampener", "SkillChipCombatDampener",
        "SkillChipTiderDampener", "SkillChipPsionicAmplifier",
        "SkillChipThrowing", "SkillChipThrowingTampered", "SkillChipEndorphin", "SkillChipAdrenal", "SkillChipThyroid",
        "SkillChipProprioception",
        "SkillChipDeathSquad", "SkillChipERT", "SkillChipFreelancer",
        "SkillChipNukie", "SkillChipSyndieSoldierTeamLeader", "SkillChipSyndieSoldier",
        "SkillChipSyndieMarshal", "SkillChipSyndieVisitor", "SkillChipPirateCaptainScooner",
        "SkillChipPirateScooner", "SkillChipBlackmarketeer", "SkillChipCossack",
    ];

    private static readonly (string Variant, string Original)[] SyndicateVariants =
    [
        ("SkillChipUnarmedSyndicate", "SkillChipUnarmed"),
        ("SkillChipBludgeonSyndicate", "SkillChipBludgeon"),
        ("SkillChipShortBladeSyndicate", "SkillChipShortBlade"),
        ("SkillChipLongBladeSyndicate", "SkillChipLongBlade"),
        ("SkillChipPolearmSyndicate", "SkillChipPolearm"),
        ("SkillChipNonLethalSyndicate", "SkillChipNonLethal"),
        ("SkillChipToolSyndicate", "SkillChipTool"),
        ("SkillChipEnergySyndicate", "SkillChipEnergy"),
        ("SkillChipSMGSyndicate", "SkillChipSMG"),
        ("SkillChipPistolSyndicate", "SkillChipPistol"),
        ("SkillChipRifleSyndicate", "SkillChipRifle"),
        ("SkillChipShotgunSyndicate", "SkillChipShotgun"),
        ("SkillChipSniperSyndicate", "SkillChipSniper"),
        ("SkillChipLaserSyndicate", "SkillChipLaser"),
        ("SkillChipHeavySyndicate", "SkillChipHeavy"),
        ("SkillChipFieldMedicineSyndicate", "SkillChipFieldMedicine"),
        ("SkillChipDatabaseSyndicate", "SkillChipDatabase"),
    ];

    private static readonly HashSet<string> StrongerSyndicateVariants = SyndicateVariants
        .Select(v => v.Variant)
        .Where(v => v is not ("SkillChipFieldMedicineSyndicate" or "SkillChipDatabaseSyndicate"))
        .ToHashSet();

    private static readonly string[] NanotrasenChips = ["SkillChipERT", "SkillChipDeathSquad"];

    private static readonly string[] ExcludedTraumaChips = ["SkillChipChef", "SkillChipLibrarian"];

    private static readonly string[] AbsentJobs = ["DClass"];

    [Test]
    public async Task EveryChipGrantsOnlyRealSkills()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var prototypes = server.ProtoMan;
        var knowledge = server.System<SharedKnowledgeSystem>();

        await server.WaitAssertion(() =>
        {
            var chips = ChipPrototypes(prototypes, server.EntMan.ComponentFactory).ToArray();
            Assert.That(chips, Is.Not.Empty, "No brain chip prototypes were loaded.");

            foreach (var chip in chips)
            {
                if (!chip.TryGetComponent<KnowledgeGrantOnWearComponent>(out var grant, server.EntMan.ComponentFactory))
                    continue;

                foreach (var id in grant.Skills.Keys)
                {
                    Assert.That(knowledge.AllKnowledges.ContainsKey(id), Is.True,
                        $"Chip {chip.ID} grants {id}, which is not in the Pirate skill catalogue.");
                    Assert.That(id.Id.StartsWith("Language") || id.Id.StartsWith("MartialArt"), Is.False,
                        $"Chip {chip.ID} still carries the unsupported payload {id}.");
                }
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ChipInventoryMatchesTheDeclaredSet()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            var found = ChipPrototypes(server.ProtoMan, server.EntMan.ComponentFactory)
                .Select(p => p.ID)
                .Where(id => id.StartsWith("SkillChip"))
                .ToArray();

            Assert.That(found, Is.EquivalentTo(ExpectedChips.Concat(SyndicateVariants.Select(v => v.Variant))),
                "The enabled chip inventory drifted from the declared set.");

            foreach (var excluded in ExcludedTraumaChips)
            {
                Assert.That(server.ProtoMan.HasIndex<EntityPrototype>(excluded), Is.False,
                    $"{excluded} is deliberately unported until its unsupported payload has a target-native design.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task SyndicateVariantsCopyTheirOriginal()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var prototypes = server.ProtoMan;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            foreach (var (variantId, originalId) in SyndicateVariants)
            {
                var variant = prototypes.Index<EntityPrototype>(variantId);
                var original = prototypes.Index<EntityPrototype>(originalId);

                Assert.That(variant.TryGetComponent<KnowledgeGrantOnWearComponent>(out var variantGrant, factory), Is.True);
                Assert.That(original.TryGetComponent<KnowledgeGrantOnWearComponent>(out var originalGrant, factory), Is.True);
                Assert.That(variantGrant!.Skills.Keys, Is.EquivalentTo(originalGrant!.Skills.Keys),
                    $"{variantId} must train the same skills as {originalId}.");

                foreach (var (skill, level) in variantGrant.Skills)
                {
                    var expected = StrongerSyndicateVariants.Contains(variantId) ? 35 : originalGrant.Skills[skill];
                    Assert.That(level, Is.EqualTo(expected), $"{variantId} grants the wrong level of {skill}.");
                }
            }
        });

        // Client merging uses the first parent to determine the winning sprite.
        await pair.Client.WaitAssertion(() =>
        {
            var expectedStates = SyndicateVariants.Select(v => (v.Variant, "syndicate"))
                .Append(("SkillChipFreelancer", "syndicate"))
                .Concat(NanotrasenChips.Select(id => (id, "icon")));

            foreach (var (chipId, state) in expectedStates)
            {
                Assert.That(pair.Client.ProtoMan.TryGetMapping(typeof(EntityPrototype), chipId, out var mapping),
                    Is.True);
                var sprite = ((SequenceDataNode) mapping!["components"]).Cast<MappingDataNode>()
                    .Single(c => ((ValueDataNode) c["type"]).Value == "Sprite");
                var firstLayer = (MappingDataNode) ((SequenceDataNode) sprite["layers"])[0];
                Assert.That(((ValueDataNode) firstLayer["state"]).Value, Is.EqualTo(state),
                    $"{chipId} lost its branded sprite to another parent.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryChipFamilyHasAName()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var loc = server.ResolveDependency<ILocalizationManager>();

        await server.WaitAssertion(() =>
        {
            var families = server.ProtoMan.EnumeratePrototypes<OrganChipFamilyPrototype>().ToArray();
            Assert.That(families, Is.Not.Empty);

            foreach (var family in families)
            {
                Assert.That(loc.HasString(family.Name), Is.True,
                    $"Chip family {family.ID} has no localized name {family.Name}, so its examine line is broken.");
            }
        });

        await pair.CleanReturnAsync();
    }

    // Null severity means the chip is not contraband.
    private static readonly (string Chip, string? Severity, string[] Departments)[] ExpectedContraband =
    [
        ("SkillChipUnarmed", "Restricted", ["Security"]),
        ("SkillChipSidearmsAdvanced", "Restricted", ["Security"]),
        ("SkillChipUnarmedSyndicate", "Syndicate", []),
        ("SkillChipDatabaseSyndicate", "Syndicate", []),
        ("SkillChipNukie", "Syndicate", []),
        ("SkillChipCossack", "Syndicate", []),
        ("SkillChipERT", "Restricted", ["CentralCommand"]),
        ("SkillChipDeathSquad", "Restricted", ["CentralCommand"]),
        ("SkillChipFreelancer", "Syndicate", []),
        ("SkillChipEducation", null, []),
        ("SkillChipCombatDampener", null, []),
        ("SkillChipEndorphin", null, []),
        ("SkillChipThrowingTampered", null, []),
        ("SkillChipPsionicAmplifier", null, []),
    ];

    [Test]
    public async Task ChipContrabandMatchesItsCategory()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            foreach (var (chipId, severity, departments) in ExpectedContraband)
            {
                var chip = server.ProtoMan.Index<EntityPrototype>(chipId);
                if (severity == null)
                {
                    Assert.That(chip.TryGetComponent<ContrabandComponent>(out _, factory), Is.False,
                        $"{chipId} should not be contraband.");
                    continue;
                }

                Assert.That(chip.TryGetComponent<ContrabandComponent>(out var contraband, factory), Is.True,
                    $"{chipId} should be {severity} contraband.");
                Assert.That(contraband!.Severity.Id, Is.EqualTo(severity), $"{chipId} has the wrong severity.");
                Assert.That(contraband.AllowedDepartments.Select(d => d.Id), Is.EquivalentTo(departments),
                    $"{chipId} is allowed to the wrong departments.");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static readonly (string Chip, bool CanRemove, bool CanSelfRemove)[] ExpectedRemoval =
    [
        ("SkillChipMagicalDampener", true, false),
        ("SkillChipCombatDampener", true, false),
        ("SkillChipTiderDampener", true, false),
        ("SkillChipPsionicAmplifier", true, true),
        ("SkillChipERT", true, true),
        ("SkillChipDeathSquad", true, true),
        ("SkillChipFreelancer", true, true),
        ("SkillChipEducation", true, true),
    ];

    [Test]
    public async Task ChipRemovalRulesMatchTheirCategory()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            foreach (var (chipId, canRemove, canSelfRemove) in ExpectedRemoval)
            {
                Assert.That(server.ProtoMan.Index<EntityPrototype>(chipId)
                    .TryGetComponent<OrganChipComponent>(out var chip, server.EntMan.ComponentFactory), Is.True);
                Assert.That((chip!.CanRemove, chip.CanSelfRemove), Is.EqualTo((canRemove, canSelfRemove)),
                    $"{chipId} has the wrong removal rules.");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static readonly (string Chip, int Literacy)[] ExpectedLiteracy =
    [
        ("SkillChipEducation", 25),
        ("SkillChipCombatEducation", 33),
        ("SkillChipEchelonEducation", 50),
        ("SkillChipEchelonEducationPilot", 50),
        ("SkillChipCombatEducationPilot", 33),
        ("SkillChipSecurityEducation", 33),
        ("SkillChipSecurityEducationPilot", 33),
        ("SkillChipERT", 50),
        ("SkillChipDeathSquad", 50),
        ("SkillChipFreelancer", 50),
        ("SkillChipNukie", 50),
        ("SkillChipSyndieMarshal", 50),
        ("SkillChipCossack", 50),
    ];

    [Test]
    public async Task ChipLiteracyMatchesTheRole()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            foreach (var (chipId, literacy) in ExpectedLiteracy)
            {
                Assert.That(server.ProtoMan.Index<EntityPrototype>(chipId)
                    .TryGetComponent<KnowledgeGrantOnWearComponent>(out var grant, factory), Is.True);
                Assert.That(grant!.Skills.GetValueOrDefault("LiteracyKnowledge"), Is.EqualTo(literacy),
                    $"{chipId} grants the wrong literacy; inherited chips must keep their parent's.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task EveryChipFitsABrain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            foreach (var chip in ChipPrototypes(server.ProtoMan, server.EntMan.ComponentFactory))
            {
                Assert.That(chip.TryGetComponent<OrganChipComponent>(out var comp, server.EntMan.ComponentFactory),
                    Is.True, $"{chip.ID} lost its OrganChip component.");
                Assert.That(comp!.Whitelist?.Components, Does.Contain("Brain"),
                    $"{chip.ID} does not whitelist brains, so nothing can install it.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task MappedJobsUseRealChipsAndFitInABrain()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var prototypes = server.ProtoMan;

        await server.WaitAssertion(() =>
        {
            var limit = BrainChipLimit(server);
            var mapped = 0;
            foreach (var job in prototypes.EnumeratePrototypes<JobPrototype>())
            {
                foreach (var special in job.Special)
                {
                    if (special is not OrganChipsSpecial chips)
                        continue;

                    mapped++;
                    Assert.That(chips.Chips, Has.Count.LessThanOrEqualTo(limit),
                        $"Job {job.ID} asks for {chips.Chips.Count} chips, but a brain holds {limit}.");
                    Assert.That(chips.Chips, Is.Unique, $"Job {job.ID} lists the same chip twice.");

                    var families = chips.Chips
                        .Select(c => prototypes.TryIndex<EntityPrototype>(c.Id, out var p)
                                     && p.TryGetComponent<OrganChipComponent>(out var comp, server.EntMan.ComponentFactory)
                            ? comp.Family
                            : null)
                        .Where(f => f != null)
                        .ToArray();
                    Assert.That(families, Is.Unique,
                        $"Job {job.ID} lists two chips of one family, so one of them can never be installed.");

                    foreach (var id in chips.Chips)
                    {
                        Assert.That(prototypes.TryIndex<EntityPrototype>(id.Id, out var proto), Is.True,
                            $"Job {job.ID} references missing chip {id}.");
                        Assert.That(
                            proto!.TryGetComponent<OrganChipComponent>(out _, server.EntMan.ComponentFactory),
                            Is.True,
                            $"Job {job.ID} references {id}, which is not a chip.");
                    }
                }
            }

            Assert.That(mapped, Is.EqualTo(ExpectedJobChips.Length),
                "The set of jobs carrying chips drifted from the declared mapping.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RepresentativeJobsReceiveTheExpectedChips()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            foreach (var (jobId, expected) in ExpectedJobChips)
            {
                Assert.That(server.ProtoMan.TryIndex<JobPrototype>(jobId, out var job), Is.True,
                    $"Job {jobId} is missing.");

                var chips = job!.Special.OfType<OrganChipsSpecial>().SelectMany(s => s.Chips).Select(c => c.Id);
                Assert.That(chips, Is.EquivalentTo(expected), $"Job {jobId} has the wrong chips.");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static int SumJobChipSkill(RobustIntegrationTest.ServerIntegrationInstance server, string jobId,
        string skill)
    {
        var job = server.ProtoMan.Index<JobPrototype>(jobId);
        var total = 0;
        foreach (var chipId in job.Special.OfType<OrganChipsSpecial>().SelectMany(s => s.Chips))
        {
            var chip = server.ProtoMan.Index<EntityPrototype>(chipId.Id);
            Assert.That(chip.TryGetComponent<KnowledgeGrantOnWearComponent>(out var grant,
                server.EntMan.ComponentFactory), Is.True, $"{chipId} grants no skills.");
            total += grant!.Skills.GetValueOrDefault(skill);
        }

        return total;
    }

    // 26 is basic training; the spread only falls again above 50, so the expert group sits at 60.
    [TestCase("SecurityCadet", 26)]
    [TestCase("SecurityOfficer", 26)]
    [TestCase("Detective", 26)]
    [TestCase("BlueshieldOfficer", 28)]
    [TestCase("Warden", 60)]
    [TestCase("HeadOfSecurity", 60)]
    [TestCase("SecurityInstructor", 60)]
    [TestCase("SalvageSpecialist", 0)]
    [TestCase("ShaftMiner", 0)]
    public async Task OnlySecurityEducationAddsMarksmanship(string jobId, int expected)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            Assert.That(SumJobChipSkill(server, jobId, "ShootingKnowledge"), Is.EqualTo(expected),
                $"Job {jobId} stacks the wrong Marksmanship bonus. Security weapon chips add to "
                + "SkillChipSecurityEducation, so change their values together.");
        });

        await pair.CleanReturnAsync();
    }

    private static readonly string[] ArmoryWeaponSkills =
    [
        "KnowledgeWeaponsPistol", "KnowledgeWeaponsLaser", "KnowledgeWeaponsRifle", "KnowledgeWeaponsSMG",
        "KnowledgeWeaponsShotgun", "KnowledgeWeaponsShield", "KnowledgeWeaponsNonLethal",
    ];

    [TestCase("SecurityOfficer")]
    [TestCase("Warden")]
    [TestCase("HeadOfSecurity")]
    [TestCase("SecurityInstructor")]
    public async Task ArmoryJobsAreTrainedForTheArmory(string jobId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            foreach (var skill in ArmoryWeaponSkills)
            {
                Assert.That(SumJobChipSkill(server, jobId, skill), Is.GreaterThanOrEqualTo(28),
                    $"Job {jobId} has no starting training for armory skill {skill}.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [TestCase("Stunsword")]
    [TestCase("Justice")]
    public async Task SecuritySwordModesUseBladeAndEnergySkills(string swordId)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var factory = server.EntMan.ComponentFactory;

        await server.WaitAssertion(() =>
        {
            var sword = server.ProtoMan.Index<EntityPrototype>(swordId);
            Assert.That(sword.TryGetComponent<WeaponClassComponent>(out var baseClass, factory), Is.True);
            Assert.That(baseClass!.Class.Id, Is.EqualTo("Sword"), $"{swordId} must start in its off mode class.");
            Assert.That(sword.TryGetComponent<ItemSwitchComponent>(out var modes, factory), Is.True);

            foreach (var (mode, state) in modes!.States)
            {
                Assert.That(state.Components?.TryGetValue("WeaponClass", out var entry), Is.True,
                    $"{swordId} mode {mode} keeps the class of the previous mode.");
                var expected = mode == modes.DefaultState ? "Sword" : "Energy";
                Assert.That(((WeaponClassComponent) entry!.Component).Class.Id, Is.EqualTo(expected),
                    $"{swordId} mode {mode} uses the wrong weapon skill.");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static int BrainChipLimit(RobustIntegrationTest.ServerIntegrationInstance server)
    {
        // Without a YAML override, map initialization uses the component's default limit.
        var factory = server.EntMan.ComponentFactory;
        return server.ProtoMan.Index<EntityPrototype>("OrganHumanBrain")
            .TryGetComponent<OrganChipContainerComponent>(out var container, factory)
            ? container.Limit
            : factory.GetComponent<OrganChipContainerComponent>().Limit;
    }

    private static int JobChipCount(RobustIntegrationTest.ServerIntegrationInstance server, string jobId)
    {
        var job = server.ProtoMan.Index<JobPrototype>(jobId);
        return job.Special?.OfType<OrganChipsSpecial>().SelectMany(s => s.Chips).Count() ?? 0;
    }

    [TestCase("SecurityCadet", 1)]
    [TestCase("SecurityOfficer", 1)]
    [TestCase("Detective", 1)]
    [TestCase("Warden", 1)]
    [TestCase("HeadOfSecurity", 1)]
    [TestCase("SecurityInstructor", 1)]
    [TestCase("BlueshieldOfficer", 0)]
    [TestCase("Brigmedic", 0)]
    [TestCase("SecurityClown", 0)]
    public async Task SecurityJobsKeepFreeChipSlots(string jobId, int freeSlots)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            Assert.That(JobChipCount(server, jobId), Is.LessThanOrEqualTo(BrainChipLimit(server) - freeSlots),
                $"Job {jobId} does not leave {freeSlots} free chip slot(s).");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task K9OfficerStartsWithoutChips()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            Assert.That(JobChipCount(server, "RoleK9Officer"), Is.Zero, "The K9 officer must not start with chips.");
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task AbsentTraumaJobsAreNotInvented()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;

        await server.WaitAssertion(() =>
        {
            foreach (var jobId in AbsentJobs)
            {
                Assert.That(server.ProtoMan.HasIndex<JobPrototype>(jobId), Is.False,
                    $"{jobId} only exists in Trauma and must not be created by this port.");
            }
        });

        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task UplinkAndCargoReferencesResolve()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var prototypes = server.ProtoMan;

        await server.WaitAssertion(() =>
        {
            Assert.That(prototypes.HasIndex<StoreCategoryPrototype>("UplinkSkills"), Is.True);

            foreach (var uplink in new[] { "UplinkImplant", "BaseUplinkRadio" })
            {
                Assert.That(prototypes.TryIndex<EntityPrototype>(uplink, out var proto), Is.True,
                    $"Uplink {uplink} is missing.");
                Assert.That(
                    proto!.TryGetComponent<StoreComponent>(out var store, server.EntMan.ComponentFactory),
                    Is.True, $"{uplink} is not a store.");
                Assert.That(store!.Categories.Select(c => c.Id), Does.Contain("UplinkSkills"),
                    $"{uplink} inherits the uplink preset but cannot reach the skills category.");
            }

            foreach (var listing in prototypes.EnumeratePrototypes<ListingPrototype>())
            {
                if (!listing.Categories.Any(c => c.Id == "UplinkSkills") || listing.ProductEntity is not { } product)
                    continue;

                Assert.That(prototypes.HasIndex<EntityPrototype>(product.Id), Is.True,
                    $"Uplink listing {listing.ID} sells missing entity {product}.");
            }

            foreach (var crate in new[]
                     {
                         "CrateSkillChipsCargo", "CrateSkillChipsEngi", "CrateSkillChipsMed",
                         "CrateSkillChipsSci", "CrateSkillChipsSec", "CrateSyndicateCombatSkillChips",
                         "CrateSkillChipsCrafting", "CrateSkillChipsCraftingAdvanced",
                         "CrateSkillChipsArmory",
                     })
            {
                Assert.That(prototypes.HasIndex<EntityPrototype>(crate), Is.True, $"Missing crate {crate}.");
            }

            foreach (var box in new[]
                     {
                         "BoxSkillChipsService", "BoxSkillChipsCargo", "BoxSkillChipsEngi",
                         "BoxSkillChipsMed", "BoxSkillChipsSci", "BoxSkillChipsSec",
                     })
            {
                Assert.That(prototypes.HasIndex<EntityPrototype>(box), Is.True, $"Missing box {box}.");
            }
        });

        await pair.CleanReturnAsync();
    }

    private static IEnumerable<EntityPrototype> ChipPrototypes(IPrototypeManager prototypes, IComponentFactory factory)
    {
        foreach (var proto in prototypes.EnumeratePrototypes<EntityPrototype>())
        {
            if (!proto.Abstract && proto.TryGetComponent<OrganChipComponent>(out _, factory))
                yield return proto;
        }
    }
}
