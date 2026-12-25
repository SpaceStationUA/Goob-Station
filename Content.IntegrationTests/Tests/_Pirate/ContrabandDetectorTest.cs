// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Server.Security.ContrabandIcons;
using Content.Goobstation.Shared.Security.ContrabandIcons.Components;
using Content.Shared._Pirate.Contraband;
using Content.Shared.Contraband;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class ContrabandDetectorTest
{
    [TestCase("Minor", DetectorGrade.Minor)]
    [TestCase("RevMinor", DetectorGrade.Minor)]
    [TestCase("Restricted", DetectorGrade.Restricted)]
    [TestCase("Major", DetectorGrade.Restricted)]
    [TestCase("Syndicate", DetectorGrade.Dangerous)]
    [TestCase("GrandTheft", DetectorGrade.Dangerous)]
    [TestCase("BloodCult", DetectorGrade.Dangerous)]
    public void LegalCategoriesMapToHudLevels(string category, DetectorGrade expected)
    {
        Assert.That(DetectorGrades.Grade(category), Is.EqualTo(expected));
    }

    [Test]
    public async Task DetectorUsesWholeVisibleOutfitAndActualId()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        EntityUid wearer = default;
        EntityUid Spawn(string id) => em.SpawnAttachedTo(id, map.GridCoords);
        void Equip(string item, string slot)
        {
            Assert.That(server.System<InventorySystem>().TryEquip(wearer, Spawn(item), slot, force: true), Is.True, slot);
        }

        await server.WaitAssertion(() =>
        {
            wearer = Spawn("MobHuman");
            Equip("ClothingHeadHelmetBasic", "head");
            // A subsequent unrelated slot change must not clear the helmet warning.
            Equip("ClothingBackpack", "back");
            Equip("WeaponPistolViper", "pocket1");
        });
        await pair.RunSeconds(0.2f);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.GetComponent<VisibleContrabandComponent>(wearer).StatusIcon.Id, Is.EqualTo("ContrabandIconContraband"));
            Equip("SecurityIDCard", "id");
        });
        await pair.RunSeconds(0.2f);
        await server.WaitAssertion(() =>
        {
            var detector = server.System<ContrabandIconsSystem>();
            Assert.That(em.GetComponent<VisibleContrabandComponent>(wearer).StatusIcon.Id, Is.EqualTo("ContrabandIconNone"));
            var hands = server.System<SharedHandsSystem>();
            Assert.That(hands.TryPickupAnyHand(wearer, Spawn("Shiv")), Is.True);
            Assert.That(detector.GetGrade(wearer), Is.EqualTo(DetectorGrade.None));
            Assert.That(hands.TryPickupAnyHand(wearer, Spawn("WeaponPistolViper")), Is.True);
            Assert.That(detector.GetGrade(wearer), Is.EqualTo(DetectorGrade.Dangerous));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task TierDetailsRequireTheDetectorAndDoNotRevealChameleonClothing()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var inventory = server.System<InventorySystem>();
            var officer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var ev = new GetContrabandDetailsEvent { Item = em.SpawnAttachedTo("WeaponPistolViper", map.GridCoords) };
            em.EventBus.RaiseLocalEvent(officer, ref ev);
            Assert.That(ev.Detector, Is.False);
            var glasses = em.SpawnAttachedTo("ClothingEyesGlassesSecurityContraDetect", map.GridCoords);
            Assert.That(inventory.TryEquip(officer, glasses, "eyes", force: true), Is.True);
            em.EventBus.RaiseLocalEvent(officer, ref ev);
            Assert.That(ev.Detector, Is.True);

            var wearer = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var hat = em.SpawnAttachedTo("ClothingHeadHatChameleon", map.GridCoords);
            Assert.That(inventory.TryEquip(wearer, hat, "head", force: true), Is.True);
            ev = new GetContrabandDetailsEvent { Item = hat };
            em.EventBus.RaiseLocalEvent(officer, ref ev);
            Assert.That(ev.Detector, Is.False);
            ev = new GetContrabandDetailsEvent { Item = em.SpawnAttachedTo("Shiv", map.GridCoords) };
            em.EventBus.RaiseLocalEvent(officer, ref ev);
            Assert.That(ev.Detector, Is.False);
            Assert.That(server.System<ContrabandIconsSystem>().GetGrade(wearer), Is.EqualTo(DetectorGrade.None));
        });
        await pair.CleanReturnAsync();
    }
}
