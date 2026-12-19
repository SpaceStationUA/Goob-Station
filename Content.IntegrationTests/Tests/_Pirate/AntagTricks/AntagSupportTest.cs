// SPDX-License-Identifier: AGPL-3.0-or-later
using System;
using System.Linq;
using Content.Server._Pirate.AntagTricks;
using Content.Server._Pirate.Cargo;
using Content.Server._Pirate.Cargo.TamperSeal;
using Content.Server.Cargo.Systems;
using Content.Server.Ghost.Roles.Components;
using Content.Shared._EinsteinEngines.Language;
using Content.Shared._EinsteinEngines.Language.Components.Translators;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared._Pirate.Cargo.TamperSeal;
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate.AntagTricks;

[TestFixture]
public sealed class AntagSupportTest
{
    [Test]
    public async Task ManualTeachesEveryReaderButOrdinaryTranslatorsDoNotDecodeIt()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var manual = em.SpawnEntity("DeluxeCodespeakManual", map.GridCoords);
            var translator = em.SpawnEntity("DraconicTranslator", map.GridCoords);
            var language = server.ProtoMan.Index<LanguagePrototype>("Codespeak");
            var languages = server.System<SharedLanguageSystem>();
            var hands = server.System<SharedHandsSystem>();
            var first = em.SpawnEntity("MobHuman", map.GridCoords);
            var second = em.SpawnEntity("MobHuman", map.GridCoords);
            Assert.That(hands.TryPickupAnyHand(second, translator), Is.True);
            Assert.That(em.GetComponent<HandheldTranslatorComponent>(translator).UnderstoodLanguages.Contains(language.ID), Is.False);
            var hidden = languages.ObfuscateSpeech("Тихо, 253!", language);
            Assert.That(hidden, Does.Not.Contain("Тихо").And.Not.Contain("253").And.EndWith("!"));
            Assert.That(languages.ObfuscateSpeech("Тихо, 253!", language), Is.EqualTo(hidden));

            foreach (var reader in new[] { first, second })
            {
                Assert.That(languages.CanUnderstand(reader, language.ID), Is.False);
                Assert.That(hands.TryPickupAnyHand(reader, manual), Is.True);
                em.EventBus.RaiseLocalEvent(manual, new UseInHandEvent(reader));
                Assert.That(languages.CanUnderstand(reader, language.ID), Is.True);
                Assert.That(languages.CanSpeak(reader, language.ID), Is.True);
                Assert.That(hands.TryDrop(reader, manual), Is.True);
            }
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task RecruiterReservesOneUnoccupiedRodentForTraitorMind()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            EntityUid Spawn(string id) => em.SpawnEntity(id, map.GridCoords);
            var (agent, mind) = AntagStoreTest.Agent(em, map.GridCoords, "Passenger");
            var crew = Spawn("MobHuman");
            var item = Spawn("PirateAnimalRecruiter");
            var spare = Spawn("PirateAnimalRecruiter");
            var occupied = Spawn("MobMouse");
            var mouse = Spawn("MobMouse");
            var hamster = Spawn("MobHamster");
            var hands = server.System<SharedHandsSystem>();
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(null).Owner, occupied);

            void Apply(EntityUid user, EntityUid device, EntityUid target) =>
                em.EventBus.RaiseLocalEvent(device, new AfterInteractEvent(user, device, target, map.GridCoords, true));

            Assert.That(hands.TryPickupAnyHand(crew, item), Is.True);
            Apply(crew, item, mouse);
            Assert.That(em.HasComponent<AnimalRecruitComponent>(mouse), Is.False);
            Assert.That(hands.TryDrop(crew, item), Is.True);
            Assert.That(hands.TryPickupAnyHand(agent, item), Is.True);
            Apply(agent, item, crew);
            Apply(agent, item, occupied);
            var protectedPet = Spawn("MobMouse");
            em.EnsureComponent<StealTargetComponent>(protectedPet);
            Apply(agent, item, protectedPet);
            Assert.That(em.HasComponent<AnimalHandlerComponent>(mind), Is.False);
            Apply(agent, item, mouse);
            Assert.That(em.IsQueuedForDeletion(item), Is.True);
            Assert.That(em.GetComponent<AnimalHandlerComponent>(mind).Recruit, Is.EqualTo(mouse));
            var role = em.GetComponent<GhostRoleComponent>(mouse);
            Assert.That(role.MindRoles.Single().Id, Is.EqualTo("MindRoleGhostRoleTeamAntagonist"));
            Assert.That(server.System<SharedLanguageSystem>().CanSpeak(mouse, "TauCetiBasic"), Is.True);
            Assert.That(hands.TryPickupAnyHand(agent, spare), Is.True);
            Apply(agent, spare, hamster);
            Assert.That(em.HasComponent<AnimalRecruitComponent>(hamster), Is.False);
            Assert.That(em.IsQueuedForDeletion(spare), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ReplacementChangesOnlyAppearanceAndBreaksWhenOpened()
    {
        await using var pair = await PoolManager.GetServerClient();
        var server = pair.Server;
        var em = server.EntMan;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var user = em.SpawnEntity("MobHuman", map.GridCoords);
            var item = em.SpawnEntity("PirateCounterfeitSeal", map.GridCoords);
            Assert.That(server.System<SharedHandsSystem>().TryPickupAnyHand(user, item), Is.True);
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            var bank = em.EnsureComponent<StationBankAccountComponent>(station);
            var cargo = server.System<CargoSystem>();
            var crate = em.SpawnEntity("CrateGenericSteel", map.GridCoords);
            var order = new CargoOrderData(7, "CrateGenericSteel", "crate", 100, 1, "User", "", "Medical", 0);
            var delivery = new CargoDeliveryEvent(station, order, true);
            em.EventBus.RaiseLocalEvent(crate, ref delivery);
            var seal = em.GetComponent<TamperSealComponent>(crate);
            Assert.That(seal.OrderId, Is.EqualTo(order.OrderId));
            void Apply() => em.EventBus.RaiseLocalEvent(item, new AfterInteractEvent(user, item, crate, map.GridCoords, true));
            Apply();
            Assert.That(em.IsQueuedForDeletion(item), Is.False);
            // Break only the original ribbon. The crate itself must survive the delivery.
            var tear = new DoAfterArgs(em, user, TimeSpan.Zero, new TamperSealDestroyedDoAfterEvent(), crate, target: crate);
            Assert.That(server.System<SharedDoAfterSystem>().TryStartDoAfter(tear), Is.True);
            Assert.That(em.IsQueuedForDeletion(crate), Is.False);
            var balance = cargo.GetBalanceFromAccount((station, bank), "Cargo");
            Assert.That(seal.AppearsSealed, Is.False);
            Apply();
            Assert.That(em.IsQueuedForDeletion(item), Is.True);
            Assert.That(seal.AppearsSealed, Is.True);
            Assert.That(seal.CounterfeitOrderId, Is.Not.Null.And.Not.EqualTo(order.OrderId));
            Assert.That(seal.Opened && seal.Destroyed, Is.True);
            Assert.That(em.GetComponent<CargoSealSettlementComponent>(crate).Settled, Is.True);
            var attempt = new StorageOpenAttemptEvent(user, false);
            em.EventBus.RaiseLocalEvent(crate, ref attempt);
            Assert.That(attempt.Cancelled, Is.False);
            var opened = new StorageAfterOpenEvent();
            em.EventBus.RaiseLocalEvent(crate, ref opened);
            Assert.That(seal.AppearsSealed, Is.False);
            Assert.That(seal.CounterfeitOrderId, Is.Null);
            Assert.That(cargo.GetBalanceFromAccount((station, bank), "Cargo"), Is.EqualTo(balance));
        });
        await pair.CleanReturnAsync();
    }
}
