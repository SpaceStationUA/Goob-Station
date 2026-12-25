// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Globalization;
using System.Linq;
using Content.Client.UserInterface.Systems.Chat;
using Content.Pirate.Shared.Phones.Components;
using Content.Server.DeviceLinking.Systems;
using Content.Server.Speech.EntitySystems;
using Content.Server.VoiceMask;
using Content.Shared._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared.Chat;
using Content.Shared.Containers.ItemSlots;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Inventory;
using Content.Shared.Light.Components;
using Content.Shared.Speech;
using Content.Shared.Storage.Components;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;

namespace Content.IntegrationTests.Tests._Pirate.Service;

[TestFixture]
public sealed class RotaryPhoneTest
{
    [TestCase("RotaryPhoneStandSecurity911")]
    [TestCase("RotaryPhoneStandWallSecurity911")]
    public async Task CallControlsLightAndHangsUpAtBothEnds(string brigPhone)
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var hands = server.System<SharedHandsSystem>();
        var links = server.System<DeviceLinkSystem>();

        await server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            EntityUid PickUp(EntityUid stand, EntityUid user)
            {
                Assert.That(slots.TryEject(stand, "phone", null, out var item, doAfter: false), Is.True);
                Assert.That(hands.TryPickupAnyHand(user, item!.Value), Is.True);
                return item.Value;
            }

            var crate = Spawn("CrateRotaryPhone");
            var packs = em.GetComponent<EntityStorageComponent>(crate).Contents.ContainedEntities;
            Assert.That(packs.Count, Is.EqualTo(5));
            Assert.That(packs.All(p => em.GetComponent<MetaDataComponent>(p).EntityPrototype?.ID == "RotaryPhoneFlatPack"), Is.True);

            var origin = Spawn("RotaryPhoneStandNoRot");
            var target = Spawn(brigPhone);
            var alice = Spawn("MobHuman");
            var bob = Spawn("MobHuman");
            var first = PickUp(origin, alice);
            var caller = em.GetComponent<RotaryPhoneComponent>(first);
            var destination = em.GetComponent<RotaryPhoneHolderComponent>(target);
            Assert.That(destination.PhoneNumber, Is.EqualTo(911));
            var second = destination.ConnectedPhone!.Value;
            var receiver = em.GetComponent<RotaryPhoneComponent>(second);
            Assert.That(receiver.Name, Is.EqualTo("Бріг"));
            Assert.That(receiver.Category?.Id, Is.EqualTo("Security"));
            Assert.That(caller.PhoneNumber, Is.InRange(11111, 99999));

            var lamp = Spawn("Poweredlight");
            var light = em.GetComponent<PoweredLightComponent>(lamp);
            links.SaveLinks(null, target, lamp, [("PhoneRingPort", "Off"), ("PhonePickupPort", "On"), ("PhoneHangupPort", "Off")]);
            links.SaveLinks(null, origin, lamp, [("PhoneOutgoingPort", "On")]);
            void Press(EntityUid actor, int digit) =>
                em.EventBus.RaiseLocalEvent(first, new PhoneKeypadMessage(digit) { Actor = actor, UiKey = PhoneUiKey.Key });
            void Call() =>
                em.EventBus.RaiseLocalEvent(first, new PhoneDialedMessage { Actor = alice, UiKey = PhoneUiKey.Key });

            Press(bob, 4);
            Press(alice, -1);
            Press(alice, 10);
            Assert.That(caller.DialedNumber, Is.Null);
            Press(alice, 9);
            Press(alice, 1);
            Press(alice, 1);
            Call();
            Assert.That(caller.ConnectedPhone, Is.EqualTo(second));
            Assert.That(receiver.ConnectedPhone, Is.EqualTo(first));
            Assert.That(receiver.Connected || caller.Connected, Is.False, "Ringing must not relay speech.");
            Assert.That(light.On, Is.False);
            Assert.That(PickUp(target, bob), Is.EqualTo(second));
            Assert.That(light.On, Is.True);
            Assert.That(receiver.Connected && caller.Connected, Is.True);
            Assert.That(receiver.ConnectedPlayer, Is.EqualTo(bob));
            Assert.That(slots.TryInsert(origin, "phone", second, bob), Is.False, "A handset belongs to one stand.");
            Assert.That(slots.TryInsert(target, "phone", second, bob), Is.True);
            Assert.That(light.On, Is.False);
            Assert.That(receiver.ConnectedPhone, Is.Null);
            Assert.That(caller.ConnectedPhone, Is.Null);
            Assert.That(receiver.Connected || caller.Connected, Is.False);

            // Cancel the next call before answer. This must release both lines and stop both loops.
            Call();
            Assert.That(receiver.ConnectedPhone, Is.EqualTo(first));
            Assert.That(slots.TryInsert(origin, "phone", first, alice), Is.True);
            Assert.That(receiver.ConnectedPhone, Is.Null);
            Assert.That(receiver.SoundEntity, Is.Null);
            Assert.That(caller.SoundEntity, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task DirectoryFiltersHiddenNumbersAndRejectsInvalidConfiguration()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var ui = server.System<SharedUserInterfaceSystem>();
        await server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
            var stand = em.SpawnEntity("RotaryPhoneStandService", map.GridCoords);
            var previous = em.SpawnEntity("RotaryPhoneStandSecurity911", map.GridCoords);
            var hidden = em.SpawnEntity("RotaryPhoneStandMedical", map.GridCoords);
            var number = em.GetComponent<RotaryPhoneHolderComponent>(hidden).PhoneNumber!.Value;
            Assert.That(slots.TryEject(stand, "phone", null, out var item, doAfter: false), Is.True);
            var phone = item!.Value;
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, phone), Is.True);
            ui.OpenUi(phone, PhoneUiKey.Key, user);
            Assert.That(ui.TryGetUiState<PhoneBuiState>(phone, PhoneUiKey.Key, out var state), Is.True);
            var component = em.GetComponent<RotaryPhoneComponent>(phone);
            Assert.That(state!.Phones.Any(p => p.Number == component.PhoneNumber), Is.True);
            Assert.That(state.Phones.Any(p => p.Number == number), Is.True);
            em.EventBus.RaiseLocalEvent(phone, new PhoneBookPressedMessage(911) { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.DialedNumber, Is.EqualTo(911));

            // The second subscriber hides their number after this caller opened the directory.
            em.GetComponent<RotaryPhoneComponent>(slots.GetItemOrNull(hidden, "phone")!.Value).Category = "Hidden";
            em.EventBus.RaiseLocalEvent(phone, new PhoneBookPressedMessage(number) { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.DialedNumber, Is.Null);
            Assert.That(ui.TryGetUiState<PhoneBuiState>(phone, PhoneUiKey.Key, out state), Is.True);
            Assert.That(state!.Phones.Any(p => p.Number == number), Is.False);
            em.EventBus.RaiseLocalEvent(phone, new PhoneDialedMessage { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.ConnectedPhone, Is.Null);
            em.DeleteEntity(previous);

            em.EventBus.RaiseLocalEvent(phone, new PhoneCategoryChangedMessage("Hidden") { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.Category?.Id, Is.EqualTo("Service"));
            foreach (var digit in number.ToString())
                em.EventBus.RaiseLocalEvent(phone, new PhoneKeypadMessage(digit - '0') { Actor = user, UiKey = PhoneUiKey.Key });

            em.EventBus.RaiseLocalEvent(phone, new PhoneKeypadMessage(1) { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.DialedNumber, Is.EqualTo(number));
            em.EventBus.RaiseLocalEvent(phone, new PhoneDialedMessage { Actor = user, UiKey = PhoneUiKey.Key });
            Assert.That(component.ConnectedPhone, Is.EqualTo(slots.GetItemOrNull(hidden, "phone")));
            em.DeleteEntity(stand);
        });
        await pair.RunTicksSync(2);
        await server.WaitAssertion(() =>
        {
            var remaining = em.EntityQuery<RotaryPhoneComponent>().Single();
            Assert.That(remaining.ConnectedPhone, Is.Null);
            Assert.That(remaining.SoundEntity, Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [TestCase(InGameICChatType.Speak, "Draconic")]
    [TestCase(InGameICChatType.Whisper, "Draconic")]
    [TestCase(InGameICChatType.Speak, "Codespeak")]
    [TestCase(InGameICChatType.Whisper, "Codespeak")]
    public async Task PrivateCallPreservesVoiceAndLanguageOnlyWhileConnected(InGameICChatType mode, string languageId)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var client = pair.Client;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var slots = server.System<ItemSlotsSystem>();
        var hands = server.System<SharedHandsSystem>();
        EntityUid user = default;
        await server.WaitAssertion(() =>
        {
            user = em.SpawnEntity("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, user);
        });
        await pair.RunTicksSync(10);

        NetEntity receiver = default;
        await server.WaitAssertion(() =>
        {
            var origin = em.SpawnEntity("RotaryPhoneStandNoRot", map.GridCoords);
            var target = em.SpawnEntity("RotaryPhoneStandMedical", map.GridCoords);
            var caller = em.SpawnEntity("MobHuman", map.GridCoords);
            var number = em.GetComponent<RotaryPhoneHolderComponent>(target).PhoneNumber!.Value;
            Assert.That(slots.TryEject(origin, "phone", null, out var a, doAfter: false), Is.True);
            var first = a!.Value;
            Assert.That(hands.TryPickupAnyHand(caller, first), Is.True);
            em.EventBus.RaiseLocalEvent(first, new PhoneBookPressedMessage(number) { Actor = caller, UiKey = PhoneUiKey.Key });
            em.EventBus.RaiseLocalEvent(first, new PhoneDialedMessage { Actor = caller, UiKey = PhoneUiKey.Key });
            em.EventBus.RaiseLocalEvent(first, new ListenEvent("before-answer", caller));

            Assert.That(slots.TryEject(target, "phone", null, out var b, doAfter: false), Is.True);
            Assert.That(hands.TryPickupAnyHand(user, b!.Value), Is.True);
            em.EventBus.RaiseLocalEvent(first, new ListenEvent("phone-loopback", b.Value));
            receiver = em.GetNetEntity(b.Value);

            server.System<MetaDataSystem>().SetEntityName(caller, "Real Operator");
            var mask = em.SpawnEntity("ClothingMaskGasVoiceChameleon", map.GridCoords);
            Assert.That(server.System<InventorySystem>().TryEquip(caller, mask, "mask", silent: true, force: true), Is.True);
            var voice = em.GetComponent<VoiceMaskComponent>(mask);
            voice.VoiceMaskName = "Telephone Alias";
            voice.TransformSay = mode == InGameICChatType.Speak;
            voice.TransformWhisper = mode == InGameICChatType.Whisper;

            var localization = server.ResolveDependency<ILocalizationManager>();
            var culture = localization.DefaultCulture;
            try
            {
                localization.SetCulture(CultureInfo.GetCultureInfo("uk-UA"));
                var chat = server.System<SharedChatSystem>();
                chat.TrySendInGameICMessage(caller, "Connected", mode, ChatTransmitRange.Normal,
                    checkRadioPrefix: false, languageOverride: SharedLanguageSystem.Universal);

                var language = server.ProtoMan.Index<LanguagePrototype>(languageId);
                Assert.That(server.System<SharedLanguageSystem>().CanUnderstand(user, language.ID), Is.False);
                chat.TrySendInGameICMessage(caller, "Confidential", mode, ChatTransmitRange.Normal,
                    nameOverride: "Override Alias", checkRadioPrefix: false, languageOverride: language);

                if (mode == InGameICChatType.Whisper)
                {
                    var listening = server.System<ListeningSystem>();
                    var nearby = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new(1.75f, 0)));
                    var distant = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(new(2.25f, 0)));
                    listening.PingListeners(nearby, "Nearby whisper", true, "Nearby", SharedLanguageSystem.Universal);
                    listening.PingListeners(distant, "Too far", true, "Distant", SharedLanguageSystem.Universal);
                }
            }
            finally
            {
                localization.SetCulture(culture!);
            }

            Assert.That(slots.TryInsert(origin, "phone", first, caller), Is.True);
            em.EventBus.RaiseLocalEvent(first, new ListenEvent("after-hangup", caller));
        });
        await pair.RunTicksSync(20);
        await client.WaitAssertion(() =>
        {
            var messages = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>()
                .History.Select(entry => entry.Msg)
                .Where(m => m.Channel == ChatChannel.Local && m.SenderEntity == receiver).ToList();
            // Only connected transmissions within microphone range reach the handset.
            Assert.That(messages, Has.Count.EqualTo(mode == InGameICChatType.Whisper ? 3 : 2));
            if (mode == InGameICChatType.Whisper)
                Assert.That(messages[2].Message, Is.EqualTo("Nearby whisper"));
            Assert.That(messages[0].Message, Does.Contain("Connected"));
            Assert.That(messages[0].WrappedMessage, Does.Contain("Telephone Alias"));
            Assert.That(messages[1].WrappedMessage, Does.Contain("Override Alias"));
            Assert.That(messages[1].Message, Does.Not.Contain("Confidential"));
            Assert.That(messages[1].WrappedMessage, Does.Not.Contain("Confidential"));
            Assert.That(messages.Any(m => m.WrappedMessage.Contains("Real Operator")), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
