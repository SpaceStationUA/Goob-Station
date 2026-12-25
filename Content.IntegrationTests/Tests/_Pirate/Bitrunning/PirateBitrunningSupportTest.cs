// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server._Pirate.Bitrunning;
using Content.Server._Pirate.Ghost;
using Content.Server.Ghost;
using Content.Server.Ghost.Roles.Components;
using Content.Server.Mind;
using Content.Server.Power.Components;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Power;
using Content.Shared.Verbs;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests._Pirate.Bitrunning;

[TestFixture]
public sealed class PirateBitrunningSupportTest
{
    [TestCase(true)]
    [TestCase(false)]
    public async Task SupportUsesOneRetryAndRestoresOriginalGhost(bool visiting)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { InLobby = true, Dirty = true });
        var map = await pair.CreateTestMap();
        var server = pair.Server;
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            EntityUid Machine(string prototype, int x)
            {
                var uid = em.SpawnAttachedTo(prototype, new EntityCoordinates(map.Grid.Owner, x + 0.5f, 0.5f));
                var power = em.GetComponent<ApcPowerReceiverComponent>(uid);
                power.NeedsPower = false;
                power.Powered = true;
                var online = new PowerChangedEvent(true, 1);
                em.EventBus.RaiseLocalEvent(uid, ref online);
                return uid;
            }

            var game = server.System<PirateBitrunningSystem>();
            var minds = server.System<MindSystem>();
            var ghosts = server.System<GhostSystem>();
            var hands = server.System<SharedHandsSystem>();
            var player = pair.Player!;
            server.System<SharedMapSystem>().SetTile(map.Grid, new Vector2i(1, 0), map.Tile.Tile);
            var relay = Machine("PirateQuantumServer", 0);
            var console = Machine("PirateQuantumConsole", 1);
            var domain = PirateQuantumConsoleDomainState.Domains.Single(item => item.Id == "psyker_shuffle");
            Assert.That(game.EnsureMap(console, domain), Is.True);
            em.GetComponent<PirateQuantumConsoleComponent>(console).ActiveDomain = domain.Id;
            var marker = em.AllEntityUids<PirateBitrunningSpawnMarkerComponent>().First();
            var point = em.GetComponent<TransformComponent>(marker).Coordinates;
            var owner = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var runner = em.SpawnAttachedTo("MobHuman", point);
            var beacon = em.SpawnAttachedTo("PirateBitrunnerHelpBeacon", point);
            var anchor = em.SpawnAttachedTo("PirateBitrunnerDomainAnchor", point);
            Assert.That(hands.TryPickupAnyHand(runner, beacon), Is.True);
            Assert.That(hands.TryPickupAnyHand(runner, anchor), Is.True);

            void Use(EntityUid item) => em.EventBus.RaiseLocalEvent(item, new UseInHandEvent(runner));
            Use(beacon);
            Assert.That(em.GetComponent<PirateBitrunningSupportComponent>(beacon).Offer, Is.Null);
            var session = em.EnsureComponent<PirateBitrunningSessionComponent>(owner);
            session.Console = console;
            session.Avatar = runner;
            em.EnsureComponent<PirateBitrunningAvatarComponent>(runner).OwnerBody = owner;

            var remaining = game.RemainingAvatars;
            Use(anchor);
            Use(anchor);
            Assert.That(game.RemainingAvatars, Is.EqualTo(remaining + 1));
            Use(beacon);
            var offer = em.GetComponent<PirateBitrunningSupportComponent>(beacon).Offer;
            Assert.That(offer, Is.Not.Null);
            Assert.That(game.RemainingAvatars, Is.EqualTo(remaining + 1));

            var previous = minds.CreateMind(player.UserId, player.Name);
            var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            minds.TransferTo(previous.Owner, body);
            var denied = new TakeGhostRoleEvent(player);
            em.EventBus.RaiseLocalEvent(offer!.Value, ref denied);
            Assert.That(denied.TookRole, Is.False);
            Assert.That(ghosts.SpawnGhost((previous.Owner, previous.Comp), map.GridCoords, visiting), Is.Not.Null);
            bool CanMessage()
            {
                var verbs = new GetVerbsEvent<Verb>(player.AttachedEntity!.Value, relay, null, null, false, false, true, []);
                em.EventBus.RaiseLocalEvent(relay, verbs);
                return verbs.Verbs.Any(v => v.Text == Loc.GetString("pirate-bitrunner-message-write"));
            }

            var messages = em.GetComponent<PirateQuantumServerComponent>(relay);
            Assert.That(CanMessage(), Is.False);
            messages.AllowGhostMessages = true;
            Assert.That(CanMessage(), Is.EqualTo(!visiting));
            messages.NextMessage[player.UserId] = server.Timing.CurTime + TimeSpan.FromSeconds(30);
            Assert.That(CanMessage(), Is.False);

            var respawn = server.System<PirateGhostRespawnSystem>();
            var before = respawn.GetDebugState(player.UserId);
            Assert.That(before.TimerArmed, Is.EqualTo(!visiting));
            var accepted = new TakeGhostRoleEvent(player);
            em.EventBus.RaiseLocalEvent(offer.Value, ref accepted);
            Assert.That(accepted.TookRole, Is.True);
            Assert.That(respawn.GetDebugState(player.UserId), Is.EqualTo(before));
            Assert.That(game.RemainingAvatars, Is.EqualTo(remaining));
            Assert.That(em.GetComponent<PirateBitrunningThreatMeterComponent>(relay).Score, Is.EqualTo(2));
            var helper = player.AttachedEntity!.Value;
            Assert.That(em.GetComponent<PirateBitrunningThreatActorComponent>(helper).Role,
                Is.EqualTo(PirateBitrunningThreatRole.Helper));
            Assert.That(em.HasComponent<PirateBitrunningCombatantComponent>(helper), Is.True);
            Assert.That(em.HasComponent<PirateBitrunningEcholocationComponent>(helper), Is.True);
            Assert.That(em.HasComponent<PirateBitrunningAvatarComponent>(helper), Is.False);
            var repeated = new TakeGhostRoleEvent(player);
            em.EventBus.RaiseLocalEvent(offer.Value, ref repeated);
            Assert.That(repeated.TookRole, Is.False);

            em.RemoveComponent<PirateBitrunningSessionComponent>(owner);
            if (visiting)
                em.DeleteEntity(helper);

            game.UnloadDomain();
            Assert.That(respawn.GetDebugState(player.UserId), Is.EqualTo(before));
            Assert.That(minds.TryGetMind(player.UserId, out var restored, out _), Is.True);
            Assert.That(restored, Is.EqualTo(previous.Owner));
            Assert.That(em.GetComponent<GhostComponent>(player.AttachedEntity!.Value).CanReturnToBody, Is.EqualTo(visiting));
            if (visiting)
                Assert.That(previous.Comp.OwnedEntity, Is.EqualTo(body));
        });
        await pair.CleanReturnAsync();
    }
}
