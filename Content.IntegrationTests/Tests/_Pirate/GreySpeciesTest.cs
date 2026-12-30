// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.Goobstation.Shared.Possession;
using Content.Server._EinsteinEngines.Language;
using Content.Server.Atmos.Components;
using Content.Server.Station.Systems;
using Content.Shared._DV.Carrying;
using Content.Shared._Pirate.Grappling.Components;
using Content.Shared._Pirate.Knowledge;
using Content.Shared._Pirate.MindLink;
using Content.Shared._Shitmed.Antags.Abductor;
using Content.Shared._Starlight.CollectiveMind;
using Content.Shared.Actions;
using Content.Shared.Chat;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mind;
using Content.Shared.Preferences;
using Content.Shared.Roles;
using Robust.Client.UserInterface;
using Robust.Shared.GameObjects;

namespace Content.IntegrationTests.Tests._Pirate;

[TestFixture]
public sealed class GreySpeciesTest
{
    [Test]
    public async Task PassengerAndAbductorRolesHaveSeparateCapabilities()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        var scientist = await server.AddDummySession("GreyScientist");
        EntityUid crew = default, antag = default;
        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var species = server.ProtoMan.Index<SpeciesPrototype>("Abductor");
            Assert.That(species.RoundStart, Is.True);
            Assert.That(species.Sexes, Is.EquivalentTo(new[] { Sex.Unsexed }));
            var profile = HumanoidCharacterProfile.DefaultWithSpecies(species.ID).WithSex(Sex.Unsexed);
            var spawning = server.System<StationSpawningSystem>();
            crew = spawning.SpawnPlayerMob(map.GridCoords, "Passenger", profile, station: null);
            antag = em.SpawnAttachedTo("MobAbductorScientist", map.GridCoords);
            Assert.That(em.GetComponent<CollectiveMindComponent>(crew).Minds.Keys,
                Is.EquivalentTo(new[] { "Abductormind" }));
            Assert.That(em.GetComponent<CollectiveMindComponent>(antag).Minds.Keys,
                Is.EquivalentTo(new[] { "AbductormindAntag" }));
            var minds = server.System<SharedMindSystem>();
            minds.TransferTo(minds.CreateMind(pair.Player!.UserId), crew);
            minds.TransferTo(minds.CreateMind(scientist.UserId), antag);

            string Prototype(EntityUid uid) => em.GetComponent<MetaDataComponent>(uid).EntityPrototype!.ID;
            string[] Actions(EntityUid uid) => server.System<SharedActionsSystem>().GetActions(uid)
                .Select(a => Prototype(a.Owner)).ToArray();
            string[] Channels(EntityUid uid) => em.GetComponent<CollectiveMindComponent>(uid).Channels
                .Select(channel => channel.Id).ToArray();

            Assert.That(Prototype(crew), Is.EqualTo("MobAbductor"));
            Assert.That(em.HasComponent<AbductorComponent>(crew), Is.False);
            Assert.That(em.HasComponent<CarriableComponent>(crew), Is.True);
            Assert.That(em.HasComponent<GrappleTargetComponent>(crew), Is.True);
            Assert.That(em.HasComponent<PressureImmunityComponent>(crew), Is.False);
            Assert.That(Actions(crew), Does.Contain("ActionMindLink"));
            Assert.That(Actions(crew), Does.Not.Contain("ActionReturnToShip"));
            Assert.That(Channels(crew), Is.EquivalentTo(new[] { "Abductormind" }));
            Assert.That(em.HasComponent<AbductorComponent>(antag), Is.True);
            Assert.That(em.HasComponent<PressureImmunityComponent>(antag), Is.True);
            Assert.That(Actions(antag), Does.Contain("ActionReturnToShip"));
            Assert.That(Channels(antag), Is.EquivalentTo(new[] { "AbductormindAntag" }));

            var languages = em.GetComponent<LanguageKnowledgeComponent>(crew);
            Assert.That(languages.SpokenLanguages.Select(p => p.Id), Is.EquivalentTo(new[] { "Xeeplian" }));
            Assert.That(languages.UnderstoodLanguages.Select(p => p.Id), Does.Contain("TauCetiBasic"));
            var held = server.System<SharedHandsSystem>().EnumerateHeld(crew).Select(Prototype);
            Assert.That(held, Does.Contain("XeeplianTranslator"));

            foreach (var id in new[] { "Captain", "SecurityOfficer", "Pilot", "Magistrate", "WardenHelper" })
            {
                var job = server.ProtoMan.Index<JobPrototype>(id);
                Assert.That(server.System<SharedRoleSystem>().GetRoleRequirements(job)!.OfType<SpeciesRequirement>()
                    .Any(r => r.Inverted && r.Species.Contains(species.ID)), Is.True, id);
            }
        });

        await pair.RunTicksSync(5);
        await server.WaitAssertion(() =>
        {
            var knowledge = server.System<SharedKnowledgeSystem>();
            int Surgery(EntityUid mob)
                => SharedKnowledgeSystem.GetMastery(knowledge.GetKnowledgeLevel(mob, "SurgeryKnowledge"));
            Assert.That(Surgery(crew), Is.Zero);
            Assert.That(Surgery(antag), Is.EqualTo(3));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task PrivateLinkChecksRangeAndRestrictsOrdinaryRecipientsToReplies()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var (server, client) = pair;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        var grey = await server.AddDummySession("GreySender");
        var other = await server.AddDummySession("GreyBystander");
        await pair.RunTicksSync(5);
        EntityUid sender = default, recipient = default, bystander = default;
        await server.WaitAssertion(() =>
        {
            var minds = server.System<SharedMindSystem>();
            sender = em.SpawnAttachedTo("MobAbductor", map.GridCoords);
            recipient = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(Vector2.UnitX));
            bystander = em.SpawnAttachedTo("MobHuman", map.GridCoords.Offset(Vector2.UnitY * 21));
            minds.TransferTo(minds.CreateMind(grey.UserId), sender);
            minds.TransferTo(minds.CreateMind(pair.Player!.UserId), recipient);
            minds.TransferTo(minds.CreateMind(other.UserId), bystander);
        });
        await pair.RunTicksSync(5);

        const string question = "Ви мене чуєте?";
        const string reply = "Чую.";
        await server.WaitAssertion(() =>
        {
            var ui = server.System<SharedUserInterfaceSystem>();
            var transforms = server.System<SharedTransformSystem>();
            void Select(EntityUid owner, EntityUid target)
                => em.EventBus.RaiseLocalEvent(owner, new SelectMindLinkTargetMessage(em.GetNetEntity(target))
                    { Actor = owner, UiKey = MindLinkUiKey.Key });
            void Say(EntityUid owner, string text)
                => em.EventBus.RaiseLocalEvent(owner, new SendMindLinkMessage(text)
                    { Actor = owner, UiKey = MindLinkUiKey.Key });

            Assert.That(em.HasComponent<MindLinkComponent>(recipient), Is.False);
            em.EventBus.RaiseLocalEvent(sender, new OpenMindLinkEvent { Performer = sender });
            var link = em.GetComponent<MindLinkComponent>(sender);
            Assert.That(link.Window!.Targets.Select(t => t.Entity),
                Is.EquivalentTo(new[] { em.GetNetEntity(recipient) }));
            Assert.That(ui.TryGetUiState<BoundUserInterfaceState>(sender, MindLinkUiKey.Key, out _), Is.False,
                "A shared UI state would expose target names to observers.");
            ui.OpenUi(sender, MindLinkUiKey.Key, recipient);
            Assert.That(ui.IsUiOpen(sender, MindLinkUiKey.Key, recipient), Is.False);
            Select(sender, sender);
            Select(sender, bystander);
            Assert.That(link.Targets, Is.Empty);

            transforms.SetCoordinates(recipient, map.GridCoords.Offset(Vector2.UnitX * 21));
            Select(sender, recipient);
            Assert.That(link.Targets, Is.Empty, "Re-check distance after the menu was opened.");
            transforms.SetCoordinates(recipient, map.GridCoords.Offset(Vector2.UnitX));
            em.EventBus.RaiseLocalEvent(sender, new OpenMindLinkEvent { Performer = sender });
            Select(sender, recipient);
            Assert.That(link.Targets, Does.Contain(recipient));

            var incoming = em.GetComponent<MindLinkRecipientComponent>(recipient);
            Assert.That(incoming.ReplyAction, Is.Not.Null);
            Assert.That(incoming.ReplyInitiators, Is.EquivalentTo(new[] { sender }));
            Say(sender, new string('x', SendMindLinkMessage.MaxLength + 1));
            Say(sender, question);
            transforms.SetCoordinates(sender, map.GridCoords.Offset(Vector2.UnitX * 24));
            em.EventBus.RaiseLocalEvent(recipient, new ReplyMindLinkEvent { Performer = recipient });
            var temporary = em.GetComponent<MindLinkComponent>(recipient);
            Assert.That(temporary.PendingReplyTarget, Is.EqualTo(sender), "Established links persist outside the initial range.");
            transforms.SetCoordinates(bystander, map.GridCoords);
            em.EventBus.RaiseLocalEvent(recipient, new OpenMindLinkEvent { Performer = recipient });
            Select(recipient, bystander);
            Assert.That(temporary.Targets, Is.Empty);
            Assert.That(em.HasComponent<MindLinkRecipientComponent>(bystander), Is.False);
            Say(recipient, reply);
        });

        await pair.RunTicksSync(8);
        await client.WaitAssertion(() =>
        {
            var chat = client.ResolveDependency<IUserInterfaceManager>().GetUIController<ChatUIController>();
            var messages = chat.History.Where(entry => entry.Msg.Channel == ChatChannel.Telepathic);
            Assert.That(messages.Select(entry => entry.Msg.Message), Is.EquivalentTo(new[] { question, reply }));
        });
        await server.WaitAssertion(() =>
        {
            em.EnsureComponent<PossessionImmuneComponent>(recipient);
            Assert.That(em.GetComponent<MindLinkComponent>(sender).Targets, Is.Empty);
            Assert.That(em.HasComponent<MindLinkRecipientComponent>(recipient), Is.False);
            Assert.That(em.HasComponent<MindLinkComponent>(recipient), Is.False);
            Assert.That(server.System<SharedUserInterfaceSystem>().IsUiOpen(recipient, MindLinkUiKey.Key), Is.False);
        });
        await pair.CleanReturnAsync();
    }
}
