// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Silicons.Laws;
using Content.Server.Station.Systems;
using Content.Shared._Shitmed.Medical.Surgery;
using Content.Shared.Access.Components;
using Content.Shared.Inventory;
using Content.Shared.PDA;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Random;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Storage;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class StationJobsTest
{
    [Test]
    public async Task JobSpawnsWithItsOwnPdaAndAccess()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var spawns = server.System<StationSpawningSystem>();
            var inventory = server.System<InventorySystem>();
            string Prototype(EntityUid uid) => entities.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
            EntityUid Equipped(EntityUid mob, string slot)
            {
                Assert.That(inventory.TryGetSlotEntity(mob, slot, out var item), Is.True, slot);
                return item!.Value;
            }

            foreach (var (job, access) in new[]
                     {
                         ("Surgeon", "Medical"),
                         ("Pilot", "External"),
                         ("WardenHelper", "Armory"),
                         ("Magistrate", "Lawyer"),
                     })
            {
                var mob = spawns.SpawnPlayerMob(map.GridCoords, job, new HumanoidCharacterProfile(), station: null);
                var pda = Equipped(mob, "id");
                Assert.That(Prototype(pda), Is.EqualTo($"{job}PDA"));
                var card = entities.GetComponent<PdaComponent>(pda).ContainedId;
                Assert.That(card, Is.Not.Null);
                Assert.That(Prototype(card!.Value), Is.EqualTo($"{job}IDCard"));
                var tags = entities.GetComponent<AccessComponent>(card.Value).Tags;
                Assert.That(tags.Any(tag => tag.Id == access), Is.True, job);
                if (job != "Surgeon")
                    continue;

                Assert.That(Prototype(Equipped(mob, "mask")), Is.EqualTo("ClothingMaskSterile"));
                Assert.That(entities.GetComponent<SurgerySpeedModifierComponent>(mob).SpeedModifier, Is.EqualTo(2.5f));
                var belt = entities.GetComponent<StorageComponent>(Equipped(mob, "belt"));
                Assert.That(belt.Container.ContainedEntities.Select(Prototype), Is.EquivalentTo(new[]
                {
                    "Hemostat", "Scalpel", "Retractor", "Cautery", "Drill", "SawElectric", "Bonesetter",
                }));
            }

            var vox = HumanoidCharacterProfile.DefaultWithSpecies("Vox");
            var surgeon = spawns.SpawnPlayerMob(map.GridCoords, "Surgeon", vox, station: null);
            Assert.That(Prototype(Equipped(surgeon, "mask")), Is.EqualTo("ClothingMaskBreathMedical"));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task StationAiUsesSelectedLawsEvenAfterMapInit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var spawns = server.System<StationSpawningSystem>();
            var laws = server.System<SiliconLawSystem>();
            var weights = server.ProtoMan.Index<WeightedRandomPrototype>("StationAiLoadoutRandomLawsets").Weights;
            Assert.That(weights, Is.Not.Empty);
            foreach (var (id, weight) in weights)
            {
                Assert.That(weight, Is.GreaterThan(0f));
                Assert.That(server.ProtoMan.HasIndex<SiliconLawsetPrototype>(id), Is.True, id);
            }

            string SpawnWithLaws(params string[] selections)
            {
                var role = new RoleLoadout("JobStationAi");
                role.SelectedLoadouts["StationAiLaws"] = selections.Select(id => new Loadout { Prototype = id }).ToList();
                var profile = new HumanoidCharacterProfile().WithLoadout(role);
                var brain = spawns.SpawnPlayerMob(map.GridCoords, "StationAi", profile, station: null);
                var provider = server.EntMan.GetComponent<SiliconLawProviderComponent>(brain);
                var actual = laws.GetLaws(brain);
                var expected = laws.GetLawset(provider.Laws);
                Assert.That(actual.Laws.Select(law => law.LawString), Is.EqualTo(expected.Laws.Select(law => law.LawString)));
                return provider.Laws.Id;
            }

            Assert.That(SpawnWithLaws(), Is.EqualTo("NTDefault"));
            Assert.That(SpawnWithLaws("StationAiLawsetCrewsimov"), Is.EqualTo("Crewsimov"));
            Assert.That(SpawnWithLaws("StationAiLawsetCorporate"), Is.EqualTo("Corporate"));
            Assert.That(weights.ContainsKey(SpawnWithLaws("StationAiLawsetRandom")), Is.True);
            Assert.That(SpawnWithLaws("StationAiLawsetCorporate", "StationAiLawsetCrewsimov"), Is.EqualTo("NTDefault"));
        });
        await pair.CleanReturnAsync();
    }
}
