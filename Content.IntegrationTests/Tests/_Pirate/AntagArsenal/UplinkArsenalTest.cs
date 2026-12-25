// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Lathe;
using Content.Server.Power.Components;
using Content.Server.Silicons.Laws;
using Content.Server.Store.Conditions;
using Content.Shared.FixedPoint;
using Content.Shared.Materials;
using Content.Shared.Research.Components;
using Content.Shared.Research.Prototypes;
using Content.Shared.Research.Systems;
using Content.Shared.Silicons.Borgs;
using Content.Shared.Silicons.Borgs.Components;
using Content.Shared.Store;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.AntagArsenal;

[TestFixture]
public sealed class UplinkArsenalTest
{
    [Test]
    public async Task AgentOnlyCatalogHasExpectedPricesAndJobs()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var entities = server.EntMan;
            var buyer = entities.SpawnAttachedTo("MobHuman", map.GridCoords);
            var agent = entities.SpawnAttachedTo("Pen", map.GridCoords);
            var nuke = entities.SpawnAttachedTo("BaseUplinkRadio50TCNukeOps", map.GridCoords);

            void Check(string id, string product, int cost, int reputation, params string[] jobs)
            {
                var listing = server.ProtoMan.Index<ListingPrototype>(id);
                Assert.That(listing.ProductEntity?.Id, Is.EqualTo(product), id);
                Assert.That(listing.Cost["Telecrystal"], Is.EqualTo(FixedPoint2.New(cost)), id);
                Assert.That(listing.Reputation, Is.EqualTo(reputation), id);
                var conditions = listing.Conditions!;
                var store = conditions.OfType<StoreWhitelistCondition>().Single();
                Assert.That(store.Condition(new ListingConditionArgs(buyer, agent, listing, entities)), Is.True, id);
                Assert.That(store.Condition(new ListingConditionArgs(buyer, nuke, listing, entities)), Is.False, id);
                var allowed = conditions.OfType<BuyerJobCondition>().SelectMany(c => c.Whitelist!).Select(p => p.Id);
                Assert.That(allowed, Is.EquivalentTo(jobs), id);
                var departments = conditions.OfType<BuyerDepartmentCondition>().SelectMany(c => c.Whitelist!).Select(p => p.Id);
                Assert.That(departments, Is.EquivalentTo(id == "UplinkBlueprintExosuitFabricatorSyndieModuleBasic"
                    ? new[] { "Science" } : Array.Empty<string>()), id);
            }

            Check("UplinkShredder", "WeaponShredder", 30, 20, "Musician");
            Check("UplinkBloodredHeadphones", "ClothingMultipleBloodredHeadphones", 5, 20);
            Check("UplinkHobbyistSpellBook", "HobbyistSpellBook", 40, 40, "Chaplain", "Librarian");
            Check("UplinkIntercontinentalChampionBelt", "ClothingBeltIntercontinentalChampion", 40, 40);
            Check("UplinkBlueprintExosuitFabricatorSyndieModuleBasic", "BlueprintExosuitFabricatorSyndieModuleBasic", 30, 40);
            Check("UplinkWehHewChair", "CrateWehHewChairBundle", 20, 20);
            Check("UplinkBulletcatcher", "BulletCatcherBox", 35, 40, "Clown");
            Check("UplinkClothingShoesSkatesSyndicate", "ClothingShoesSkatesSyndicate", 15, 20);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task BlueprintPrintsExactlyOneCompatibleModuleWithoutChangingLaws()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var entities = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var fab = entities.SpawnAttachedTo("ExosuitFabricator", map.GridCoords);
            entities.RemoveComponent<ApcPowerReceiverComponent>(fab);
            var autolathe = entities.SpawnAttachedTo("Autolathe", map.GridCoords);
            var blueprint = entities.SpawnAttachedTo("BlueprintExosuitFabricatorSyndieModuleBasic", map.GridCoords);
            var schematics = server.System<BlueprintSystem>();
            var lathe = server.System<LatheSystem>();
            ProtoId<LatheRecipePrototype> recipeId = "BorgModuleSyndicateWeapon";
            var recipe = server.ProtoMan.Index(recipeId);
            var item = (blueprint, entities.GetComponent<BlueprintComponent>(blueprint));
            Assert.That(schematics.TryInsertBlueprint((autolathe, entities.GetComponent<BlueprintReceiverComponent>(autolathe)), item, null), Is.False);
            Assert.That(schematics.TryInsertBlueprint((fab, entities.GetComponent<BlueprintReceiverComponent>(fab)), item, null), Is.True);
            Assert.That(lathe.TryAddToQueue(fab, recipe, 1), Is.False, "Insufficient materials must not consume the blueprint");
            foreach (var (material, amount) in recipe.Materials)
                Assert.That(server.System<SharedMaterialStorageSystem>().TryChangeMaterialAmount(fab, material, amount * 3), Is.True);

            Assert.That(lathe.CanProduce(fab, recipe, 2), Is.False, "The menu must reject batches for a single-use blueprint");
            Assert.That(lathe.CanProduce(fab, recipe, 1), Is.True);
            Assert.That(lathe.TryAddToQueue(fab, recipe, 2), Is.False);
            Assert.That(lathe.TryAddToQueue(fab, recipe, 1), Is.True);
            Assert.That(lathe.TryAddToQueue(fab, recipe, 1), Is.False, "No same-tick replay");
            Assert.That(entities.EntityExists(blueprint), Is.False);
            Assert.That(lathe.TryStartProducing(fab), Is.True);
        });
        await pair.RunTicksSync(300);
        await server.WaitAssertion(() =>
        {
            var module = server.System<EntityLookupSystem>().GetEntitiesInRange<BorgModuleComponent>(map.GridCoords, 3f).Single();
            Assert.That(entities.GetComponent<MetaDataComponent>(module.Owner).EntityPrototype?.ID, Is.EqualTo("BorgModuleSyndicateWeapon"));
            var borg = entities.SpawnAttachedTo("BorgChassisGeneric", map.GridCoords);
            var chassis = entities.GetComponent<BorgChassisComponent>(borg);
            var laws = server.System<SiliconLawSystem>();
            var previous = laws.GetLaws(borg).Laws.Select(l => l.LawString).ToArray();
            Assert.That(previous, Is.Not.Empty);
            var borgs = server.System<SharedBorgSystem>();
            var incompatible = entities.SpawnAttachedTo("XenoborgHeavy", map.GridCoords);
            Assert.That(borgs.CanInsertModule(incompatible, module.Owner), Is.False);
            Assert.That(borgs.CanInsertModule(borg, module.Owner), Is.True);
            borgs.InsertModule((borg, chassis), module.Owner);
            Assert.That(entities.GetComponent<TransformComponent>(module.Owner).ParentUid, Is.EqualTo(borg));
            Assert.That(laws.GetLaws(borg).Laws.Select(l => l.LawString), Is.EqualTo(previous));
        });
        await pair.CleanReturnAsync();
    }
}
