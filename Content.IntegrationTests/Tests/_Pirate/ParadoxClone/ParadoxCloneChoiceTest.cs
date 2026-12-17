// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Common.Barks;
using Content.Server.Antag;
using Content.Server.Antag.Components;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Ghost.Roles;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Objectives.Systems;
using Content.Shared._Pirate.ParadoxClone;
using Content.Shared.Access.Systems;
using Content.Shared.Gibbing.Components;
using Content.Shared.Humanoid;
using Content.Shared.Inventory;
using Content.Shared.Mind;
using Content.Shared.Players;
using Robust.Shared.GameObjects;
using Robust.Shared.Map;

namespace Content.IntegrationTests.Tests._Pirate.ParadoxClone;

[TestFixture]
public sealed class ParadoxCloneChoiceTest
{
    [TestCase("ParadoxCloneSpawn", false)]
    [TestCase("BlueshiftParadoxCloneSpawn", true)]
    public async Task WinnerChoosesBeforeSpawning(string prototype, bool hostile)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings
        {
            Connected = true,
            DummyTicker = false,
            Dirty = true,
        });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var player = pair.Player!;

        await server.WaitAssertion(() =>
        {
            var em = server.EntMan;
            var minds = server.System<SharedMindSystem>();
            var roles = server.System<GhostRoleSystem>();
            var choices = server.System<ParadoxCloneRuleSystem>();
            var ghost = em.SpawnAtPosition("MobObserver", map.GridCoords);
            minds.TransferTo(player.GetMind()!.Value, ghost, ghostCheckOverride: true);
            var original = em.SpawnAtPosition("MobHuman", map.GridCoords);
            var inventory = server.System<InventorySystem>();
            Assert.That(inventory.SpawnItemInSlot(original, "jumpsuit", "ClothingUniformJumpsuitMedicalDoctor", true), Is.True);
            Assert.That(inventory.SpawnItemInSlot(original, "id", "MedicalPDA", true), Is.True);
            var cards = server.System<SharedIdCardSystem>();
            Assert.That(cards.TryFindIdCard(original, out var id), Is.True);
            id.Comp.LocalizedJobTitle = hostile ? "Лікар невідкладної медичної допомоги" : "Хірург";
            id.Comp.JobIcon = "JobIconSurgeon";
            var appearance = em.GetComponent<HumanoidAppearanceComponent>(original);
            server.System<SharedHumanoidAppearanceSystem>().SetBarkVoice(original, "Bass", appearance);
            var mind = minds.CreateMind(null, "Original");
            minds.TransferTo(mind, original, mind: mind.Comp);

            var rule = em.Spawn(prototype, MapCoordinates.Nullspace);
            var paradox = em.GetComponent<ParadoxCloneRuleComponent>(rule);
            em.GetComponent<AntagRandomSpawnComponent>(rule).Coords = map.GridCoords;
            var selection = em.GetComponent<AntagSelectionComponent>(rule);
            Assert.That(server.System<AntagSelectionSystem>().MakeAntag((rule, selection), null, selection.Definitions.Single()), Is.True);
            var (_, role) = em.EntityQuery<GhostRoleAntagSpawnerComponent, GhostRoleComponent>()
                .Single(s => s.Item1.Rule == rule);

            // Cancel once. The same spawner must be available again with a fresh identifier.
            var firstId = role.Identifier;
            Assert.That(roles.Takeover(player, firstId), Is.True);
            Assert.That(roles.Takeover(player, firstId), Is.False);
            choices.GetChoice(player)!.Close();
            Assert.That(role.Identifier, Is.Not.EqualTo(firstId));
            Assert.That(roles.Takeover(player, role.Identifier), Is.True);
            var ui = choices.GetChoice(player)!;
            Assert.That(ui.Originals.State.Names, Is.Null);
            Assert.That(player.AttachedEntity, Is.EqualTo(ghost));

            ui.HandleMessage(new ChooseParadoxSide(hostile));
            if (!hostile)
            {
                var state = ui.Originals.State;
                var index = Array.IndexOf(state.Names!, "Original");
                Assert.That(index, Is.GreaterThanOrEqualTo(0));
                ui.HandleMessage(new ChooseParadoxSide(true));
                Assert.That(player.AttachedEntity, Is.EqualTo(ghost), "Seeing the list locks in the friendly side.");
                ui.HandleMessage(new ChooseParadoxOriginal(index, state.Revision));
                Assert.That(paradox.OriginalMind, Is.EqualTo(mind.Owner));
            }
            else
                Assert.That(ui.Originals.State.Names, Is.Null);

            Assert.That(choices.GetChoice(player), Is.Null);
            Assert.That(paradox.Hostile, Is.EqualTo(hostile));
            var clone = player.AttachedEntity!.Value;
            Assert.That(clone, Is.Not.EqualTo(ghost));
            Assert.That(cards.TryFindIdCard(clone, out var cloneId), Is.True);
            Assert.That(cloneId.Comp.LocalizedJobTitle, Is.EqualTo(id.Comp.LocalizedJobTitle));
            Assert.That(em.GetComponent<MetaDataComponent>(cloneId.Owner).EntityName, Does.Contain(id.Comp.LocalizedJobTitle));
            Assert.That(cloneId.Comp.JobIcon, Is.EqualTo(id.Comp.JobIcon));
            Assert.That(em.GetComponent<HumanoidAppearanceComponent>(clone).BarkVoice, Is.EqualTo(appearance.BarkVoice));
            Assert.That(em.GetComponent<SpeechSynthesisComponent>(clone).VoicePrototypeId, Is.EqualTo(appearance.BarkVoice));
            Assert.That(em.HasComponent<ParadoxSyncComponent>(clone), Is.EqualTo(!hostile));
            Assert.That(em.HasComponent<GibOnRoundEndComponent>(clone), Is.EqualTo(hostile));
            var cloneMind = player.GetMind()!.Value;
            var objective = hostile ? "ParadoxCloneKillObjective" : "ParadoxCloneFriendObjective";
            Assert.That(minds.TryFindObjective(cloneMind, objective, out var targetObjective), Is.True);
            Assert.That(server.System<TargetObjectiveSystem>().GetTarget(targetObjective!.Value, out var target), Is.True);
            Assert.That(target, Is.EqualTo(paradox.OriginalMind));
            Assert.That(minds.TryFindObjective(cloneMind, "ParadoxCloneLivingObjective", out _), Is.True);

            // We created the spawner manually. Don't let the station event start again during map cleanup.
            em.DeleteEntity(rule);
        });

        await pair.CleanReturnAsync();
    }
}
