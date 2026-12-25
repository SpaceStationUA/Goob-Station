// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Server.Preferences.Managers;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Interaction.Events;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Radio.Components;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class PirateBitrunnerProfileTest
{
    [Test]
    public async Task DiskOnlyAppliesCompatibleAppearanceWhileCarriedByItsOperator()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var second = await server.AddDummySession("OtherBitrunner");
        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var player = pair.Player!;
            var preferences = server.ResolveDependency<IServerPreferencesManager>();
            var profile = HumanoidCharacterProfile.DefaultWithSpecies("Vox").WithName("Saved Character");
            profile.Appearance.EyeColor = Color.FromHex("#1287BC");
            var loadout = new RoleLoadout("JobBitrunner");
            loadout.SelectedLoadouts["BitrunnerJumpsuit"] = [new Loadout { Prototype = "BitrunnerJumpskirt" }];
            profile.SetLoadout(loadout);
            preferences.SetProfile(player.UserId, 0, profile).Wait();

            var system = server.System<PirateBitrunnerProfileSystem>();
            var gear = server.System<StationSpawningSystem>();
            var inventory = server.System<InventorySystem>();
            var hands = server.System<SharedHandsSystem>();
            var user = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(player, user);
            gear.EquipStartingGear(user, "BitrunnerGear");
            Assert.That(inventory.TryGetSlotEntity(user, "ears", out var headset), Is.True);
            var channels = em.GetComponent<EncryptionKeyHolderComponent>(headset!.Value).Channels;
            Assert.That(channels.Contains("Supply") && channels.Contains("Science") && channels.Contains("PirateBitrunning"), Is.True);
            Assert.That(inventory.TryUnequip(user, "pocket2", out var item, force: true), Is.True);
            var disk = item!.Value;
            var description = em.GetComponent<MetaDataComponent>(disk).EntityDescription;
            Assert.That(hands.TryPickupAnyHand(user, disk), Is.True);
            var use = new UseInHandEvent(user);
            em.EventBus.RaiseLocalEvent(disk, use);
            Assert.That(use.Handled, Is.True);
            Assert.That(em.GetComponent<MetaDataComponent>(disk).EntityDescription, Is.EqualTo(description));

            var avatar = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var body = em.GetComponent<HumanoidAppearanceComponent>(avatar);
            var name = em.GetComponent<MetaDataComponent>(avatar).EntityName;
            var originalEyes = body.EyeColor;
            var size = (body.Height, body.Width);
            Assert.That(hands.TryDrop(user, disk), Is.True);
            system.ApplyAppearance(user, avatar);
            Assert.That(body.EyeColor, Is.EqualTo(originalEyes));

            Assert.That(inventory.TryEquip(user, disk, "pocket2", force: true), Is.True);
            server.PlayerMan.SetAttachedEntity(player, null);
            server.PlayerMan.SetAttachedEntity(second, user);
            system.ApplyAppearance(user, avatar);
            Assert.That(body.EyeColor, Is.EqualTo(originalEyes), "A new operator must not inherit the previous selection.");
            server.PlayerMan.SetAttachedEntity(second, null);
            server.PlayerMan.SetAttachedEntity(player, user);
            system.ApplyAppearance(user, avatar);
            Assert.That(body.EyeColor, Is.EqualTo(profile.Appearance.EyeColor));
            Assert.That(body.Species.Id, Is.EqualTo("Human"));
            Assert.That((body.Height, body.Width), Is.EqualTo(size));
            Assert.That(em.GetComponent<MetaDataComponent>(avatar).EntityName, Is.EqualTo(name));
            Assert.That(inventory.TryGetSlotEntity(avatar, "pocket2", out _), Is.False);

            gear.EquipStartingGear(avatar, "PirateBitrunnerAvatarGear");
            Assert.That(inventory.TryGetSlotEntity(avatar, "jumpsuit", out var suit), Is.True);
            system.ApplyWardrobe(user, avatar, "PirateBitrunnerAvatarGear");
            Assert.That(em.HasComponent<PirateBitrunnerProfileVisualComponent>(suit!.Value), Is.False);
            var toggle = new GetVerbsEvent<AlternativeVerb>(user, disk, null, null, true, true, true, []);
            em.EventBus.RaiseLocalEvent(disk, toggle);
            toggle.Verbs.Single().Act!();
            Assert.That(em.GetComponent<PirateBitrunnerProfileSelectionComponent>(user).IncludeLoadout, Is.True);
            system.ApplyWardrobe(user, avatar, "PirateBitrunnerSecurityGear");
            Assert.That(em.HasComponent<PirateBitrunnerProfileVisualComponent>(suit.Value), Is.False);
            system.ApplyWardrobe(user, avatar, "PirateBitrunnerAvatarGear");
            Assert.That(em.GetComponent<PirateBitrunnerProfileVisualComponent>(suit.Value).Clothing?.Id,
                Is.EqualTo("ClothingUniformJumpskirtCargo"));
            Assert.That(em.GetComponent<MetaDataComponent>(suit.Value).EntityPrototype!.ID,
                Is.EqualTo("PirateClothingUniformJumpsuitBitrunner"));
        });
        await pair.CleanReturnAsync();
    }
}
