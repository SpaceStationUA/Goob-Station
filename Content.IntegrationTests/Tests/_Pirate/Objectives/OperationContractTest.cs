// SPDX-License-Identifier: AGPL-3.0-or-later

using System;
using System.Linq;
using System.Numerics;
using Content.Server._Pirate.Banking;
using Content.Server._Pirate.Objectives.Operations;
using Content.Server._Pirate.StationRadio;
using Content.Server.Cargo.Components;
using Content.Server.GameTicking.Rules;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Objectives;
using Content.Server.Shuttles.Components;
using Content.Shared._Pirate.Banking;
using Content.Shared._Pirate.Reputation;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared._Pirate.StationRadio.Events;
using Content.Shared.Cargo.Components;
using Content.Shared.Dataset;
using Content.Shared.DeviceLinking;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Stacks;
using Content.Shared.Station.Components;
using Content.Shared.Store.Components;
using Content.Shared.Verbs;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Localization;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.IntegrationTests.Tests._Pirate.Objectives;

[TestFixture]
public sealed class OperationContractTest
{
    [Test]
    public async Task FortuneIsNetOfOpeningCashTransfersAndWithdrawalsAndRequiresTheLastCredit()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var (body, contracts) = SpawnAgent(em, map.GridCoords);
            var mind = em.GetComponent<MindComponent>(contracts.Owner);
            var reputation = server.System<ReputationSystem>();
            var objectives = server.System<ObjectivesSystem>();
            var bank = server.System<BankCardSystem>();
            var account = bank.CreateAccount(startingBalance: 8000);
            account.Mind = em.GetNetEntity(contracts.Owner);
            void Change(int amount, BankTransactionType type)
                => Assert.That(bank.TryChangeBalance(account.AccountId, amount, type), Is.True);

            var containers = server.System<SharedContainerSystem>();
            var bag = em.SpawnAttachedTo(null, map.GridCoords);
            var pocket = containers.EnsureContainer<Container>(body, "operation-test-pocket");
            var storage = containers.EnsureContainer<Container>(bag, "operation-test-storage");
            Assert.That(containers.Insert(bag, pocket), Is.True);
            void AddCash(string id)
                => Assert.That(containers.Insert(em.SpawnAttachedTo(id, map.GridCoords), storage), Is.True);

            // OnMapInit may already have rolled the unique offer. Reuse it instead of requesting a duplicate.
            var offer = contracts.Comp.Offerings.FirstOrDefault(id => id is { } uid && em.HasComponent<FortuneConditionComponent>(uid))
                ?? objectives.TryCreateObjective(contracts.Owner, mind, "TraitorContractFortune");
            Assert.That(offer, Is.Not.Null);
            var contract = offer!.Value;
            Change(5000, BankTransactionType.Salary);
            AddCash("SpaceCash5000");
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.True);
            float? Progress() => objectives.GetProgress(contract, (contracts.Owner, mind));
            Change(3000, BankTransactionType.Transfer);
            Change(3000, BankTransactionType.Adjustment);
            Change(-1000, BankTransactionType.Withdrawal);
            AddCash("SpaceCash1000");
            Assert.That(Progress(), Is.Zero);
            AddCash("SpaceCash2500");
            Change(499, BankTransactionType.Salary);
            Change(-250, BankTransactionType.Purchase);
            Assert.That(Progress(), Is.LessThan(0.95f));
            Change(250, BankTransactionType.Refund);
            Assert.That(Progress(), Is.EqualTo(0.99f), "One credit short must still be partial at round end.");
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.False);
            Change(1, BankTransactionType.Salary);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.True);
            Change(-5000, BankTransactionType.Purchase);
            Assert.That(Progress(), Is.EqualTo(1f));
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.False);
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.EqualTo(20));
            Assert.That(objectives.TryCreateObjective(contracts.Owner, mind, "TraitorContractFortune"), Is.Null);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ThiefMustKeepTheFortuneAndNeedsNoUplink()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var body = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            var minds = server.System<SharedMindSystem>();
            var mind = minds.CreateMind(null);
            minds.TransferTo(mind.Owner, body, mind: mind.Comp);
            server.System<SharedRoleSystem>().MindAddRole(mind.Owner, "MindRoleThief", silent: true);
            var objectives = server.System<ObjectivesSystem>();
            var hands = server.System<SharedHandsSystem>();
            hands.PickupOrDrop(body, em.SpawnAttachedTo("SpaceCash5000", map.GridCoords));
            var objective = objectives.TryCreateObjective(mind.Owner, mind.Comp, "ThiefFortuneObjective")!.Value;
            Assert.That(objectives.IsCompleted(objective, mind), Is.False);
            var cash = em.SpawnAttachedTo("SpaceCash2000", map.GridCoords);
            hands.PickupOrDrop(body, cash);
            var stacks = server.System<SharedStackSystem>();
            stacks.SetCount((cash, null), 1499);
            Assert.That(objectives.GetProgress(objective, mind), Is.EqualTo(0.99f));
            stacks.SetCount((cash, null), 1500);
            Assert.That(objectives.IsCompleted(objective, mind), Is.True);
            Assert.That(hands.TryDrop(body, cash), Is.True);
            Assert.That(objectives.IsCompleted(objective, mind), Is.False);
            Assert.That(em.HasComponent<ContractsComponent>(mind.Owner), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task ThreeAudibleBroadcastsOnOriginalStationPayOnlyTheAgentOnce()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Connected = true, Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        await server.WaitAssertion(() =>
        {
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            var (agent, contracts) = SpawnAgent(em, map.GridCoords);
            var reputation = server.System<ReputationSystem>();
            var pda = em.SpawnAttachedTo("PassengerPDA", map.GridCoords);
            var store = em.GetComponent<StoreComponent>(pda);
            store.AccountOwner = contracts.Owner;
            reputation.AddContracts(agent, pda);
            var balance = store.Balance["Telecrystal"];
            // Put the radio contract in the second slot and keep the first one active.
            var other = em.Spawn("TraitorContractFortune", MapCoordinates.Nullspace);
            Assert.That(reputation.TryTakeContract(contracts, other), Is.True);
            var contract = em.Spawn("TraitorContractRadioTakeover", MapCoordinates.Nullspace);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False);

            var deck = em.SpawnAttachedTo(null, map.GridCoords);
            var player = em.EnsureComponent<VinylPlayerComponent>(deck);
            player.AllowLocalPlayback = player.Standalone = true;
            var rig = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<RadioRigComponent>(rig);
            var tx = em.SpawnAttachedTo(null, map.GridCoords);
            var transmitter = em.EnsureComponent<StationRadioServerComponent>(tx);
            server.System<SharedTransformSystem>().AnchorEntity(tx);
            var links = server.System<SharedDeviceLinkSystem>();
            links.EnsureSourcePorts(tx, "StationRadioServerPort");
            links.EnsureSourcePorts(deck, "VinylPlayerPort");
            links.EnsureSinkPorts(rig, "StationRadioRigPort");
            Assert.That(links.ToggleLink(null, tx, rig, "StationRadioServerPort", "StationRadioRigPort"), Is.True);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False, "A disconnected deck cannot broadcast.");
            Assert.That(links.ToggleLink(null, deck, rig, "VinylPlayerPort", "StationRadioRigPort"), Is.True);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.True);
            player.Standalone = false; // A linked turntable refreshes this flag on playback.
            var disc = em.GetComponent<FieldOperationComponent>(contract).Issued!.Value;
            var advert = em.GetComponent<ContractAdvertComponent>(disc);

            void Finish(float quality = 1f)
            {
                transmitter.AdvertAirtime[disc] = (quality, 1);
                var ev = new VinylFinishedEvent(deck);
                em.EventBus.RaiseLocalEvent(disc, ref ev);
            }
            Finish();
            Assert.That(advert.Broadcasts, Is.Zero, "No audience.");
            var listener = em.SpawnAttachedTo("MobHuman", map.GridCoords);
            server.PlayerMan.SetAttachedEntity(pair.Player!, listener);
            em.EnsureComponent<StationRadioReceiverComponent>(em.SpawnAttachedTo(null, map.GridCoords));
            var wrong = new ContractBroadcastEvent(rig, deck);
            em.EventBus.RaiseLocalEvent(disc, ref wrong);
            player.Resumed = true;
            Finish();
            player.Resumed = false;
            Finish(0f);
            Assert.That(advert.Broadcasts, Is.Zero);
            Finish();
            Finish();
            Assert.That(advert.Broadcasts, Is.EqualTo(1), "Replaying immediately must not count.");
            advert.NextCredit = TimeSpan.Zero;
            Finish();
            void ClaimFromPda() => em.EventBus.RaiseLocalEvent(pda,
                new ContractsCompleteMessage(1) { Actor = agent, UiKey = ContractsUiKey.Key });
            ClaimFromPda();
            Assert.That(store.Balance["Telecrystal"], Is.EqualTo(balance));
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.Zero);
            advert.NextCredit = TimeSpan.Zero;
            Finish();
            Assert.That(advert.Broadcasts, Is.EqualTo(3));
            Assert.That(store.Balance["Telecrystal"], Is.EqualTo(balance + 10));
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.EqualTo(15));
            var ui = server.System<SharedUserInterfaceSystem>();
            Assert.That(ui.TryGetUiState<ContractsState>(pda, ContractsUiKey.Key, out var state), Is.True);
            Assert.That(state!.ContractSlots[0].ObjectiveTitle, Is.Not.Null);
            Assert.That(state.ContractSlots[1].ObjectiveTitle, Is.Null);
            Assert.That(state.ContractSlots[1].NextUnlock, Is.Not.Null);
            ClaimFromPda();
            advert.NextCredit = TimeSpan.Zero;
            Finish();
            Assert.That(advert.Broadcasts, Is.EqualTo(3));
            Assert.That(store.Balance["Telecrystal"], Is.EqualTo(balance + 10));
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.EqualTo(15));
            var payouts = em.GetComponent<StationRadioPayoutsComponent>(station);
            Assert.That(payouts.LastAdvertPaid, Is.Null);
            Assert.That(payouts.AdsPaid, Is.Empty);
            Assert.That(em.HasComponent<StationBankAccountComponent>(station), Is.False);
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task LosingIssuedBeaconFailsTheContractAndAbandonmentRemovesEquipment()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var em = server.EntMan;
        EntityUid spare = default;
        await server.WaitAssertion(() =>
        {
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            em.EnsureComponent<CargoShuttleComponent>(map.Grid.Owner);
            em.EnsureComponent<ShuttleComponent>(map.Grid.Owner);
            em.EnsureComponent<TradeStationComponent>(map.Grid.Owner);
            em.SpawnAttachedTo("CargoPalletBuy", map.GridCoords);
            var reputation = server.System<ReputationSystem>();
            (Entity<ContractsComponent> Agent, EntityUid Objective, EntityUid Item) Take()
            {
                var agent = SpawnAgent(em, map.GridCoords).Contracts;
                reputation.GiveReputation(agent, 20);
                var objective = em.Spawn("TraitorContractTradeTakeover", MapCoordinates.Nullspace);
                Assert.That(reputation.TryTakeContract(agent, objective), Is.True);
                return (agent, objective, em.GetComponent<FieldOperationComponent>(objective).Issued!.Value);
            }

            var lost = Take();
            em.DeleteEntity(lost.Item);
            Assert.That(em.GetComponent<MindComponent>(lost.Agent.Owner).Objectives, Does.Not.Contain(lost.Objective));
            Assert.That(reputation.TryCompleteContract(lost.Agent, 0), Is.False);
            var abandoned = Take();
            spare = abandoned.Item;
            Assert.That(reputation.TryFailContract(abandoned.Agent, abandoned.Objective), Is.True);
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() => Assert.That(em.EntityExists(spare), Is.False));
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OnlyOwnerCanArmOnTradePalletCrewCanPauseAndOwnerCanResume()
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        var trade = await pair.CreateTestMap();
        var em = server.EntMan;
        var reputation = server.System<ReputationSystem>();
        var transform = server.System<SharedTransformSystem>();
        EntityUid item = default;
        EntityUid agent = default;
        Entity<ContractsComponent> contracts = default;
        TradeTakeoverBeaconComponent beacon = null!;

        void Use(EntityUid user)
        {
            var key = beacon.End == null ? "pirate-contract-trade-activate" : "pirate-contract-trade-disarm";
            server.System<SharedVerbSystem>().GetLocalVerbs(item, user, typeof(ActivationVerb))
                .Single(verb => verb.Text == Loc.GetString(key)).Act!();
        }

        await server.WaitAssertion(() =>
        {
            var station = em.SpawnAttachedTo(null, map.GridCoords);
            em.EnsureComponent<StationMemberComponent>(map.Grid.Owner).Station = station;
            (agent, contracts) = SpawnAgent(em, map.GridCoords);
            var mind = em.GetComponent<MindComponent>(contracts.Owner);
            var objectives = server.System<ObjectivesSystem>();
            var contract = em.Spawn("TraitorContractTradeTakeover", MapCoordinates.Nullspace);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False);
            em.EnsureComponent<TradeStationComponent>(trade.Grid.Owner);
            var member = em.EnsureComponent<StationMemberComponent>(trade.Grid.Owner);
            member.Station = station;
            var target = trade.GridCoords.Offset(new Vector2(0.5f));
            em.SpawnAttachedTo("CargoPalletBuy", target);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False, "No cargo shuttle.");
            em.EnsureComponent<CargoShuttleComponent>(map.Grid.Owner);
            em.EnsureComponent<ShuttleComponent>(map.Grid.Owner);
            Assert.That(objectives.TryCreateObjective(contracts.Owner, mind, "TraitorContractTradeTakeover"), Is.Null);
            reputation.GiveReputation(contracts, 20);
            member.Station = em.SpawnAttachedTo(null, trade.GridCoords);
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.False, "Another station owns that outpost.");
            member.Station = station;
            Assert.That(reputation.TryTakeContract(contracts, contract), Is.True);
            item = em.GetComponent<FieldOperationComponent>(contract).Issued!.Value;
            beacon = em.GetComponent<TradeTakeoverBeaconComponent>(item);
            Assert.That(beacon.Remaining, Is.EqualTo(TimeSpan.FromMinutes(6)));
            Assert.That(beacon.DisarmTime, Is.EqualTo(TimeSpan.FromSeconds(5)));
            Assert.That(server.System<SharedHandsSystem>().TryDrop(agent, item), Is.True);
            Use(agent);
            Assert.That(beacon.End, Is.Null, "Wrong grid.");
            transform.SetCoordinates(item, target);
            transform.SetCoordinates(agent, target);
            var crew = SpawnAgent(em, target).Body;
            Use(crew);
            Assert.That(beacon.End, Is.Null, "Wrong mind.");
            Use(agent);
            Assert.That(beacon.End, Is.Not.Null);
            Assert.That(em.GetComponent<TransformComponent>(item).Anchored, Is.True);
            beacon.DisarmTime = TimeSpan.FromSeconds(0.1);
            Use(crew);
            Assert.That(beacon.End, Is.Not.Null, "Disarming takes time.");
        });
        await server.WaitRunTicks(15);
        await server.WaitAssertion(() =>
        {
            Assert.That(beacon.End, Is.Null);
            Assert.That(beacon.Remaining, Is.LessThan(TimeSpan.FromMinutes(6)));
            Use(agent);
            Assert.That(beacon.End, Is.Null, "Rearming has a cooldown.");
            beacon.ReadyAt = TimeSpan.Zero;
            Use(agent);
            Assert.That(beacon.End, Is.Not.Null);
            beacon.End = TimeSpan.Zero;
        });
        await server.WaitRunTicks(2);
        await server.WaitAssertion(() =>
        {
            Assert.That(em.EntityExists(item), Is.False);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.True);
            Assert.That(reputation.TryCompleteContract(contracts, 0), Is.False);
            Assert.That(reputation.GetMindReputation(contracts.Owner), Is.EqualTo(50));
        });
        await pair.CleanReturnAsync();
    }

    [Test]
    public async Task OptionalBriefingsHaveDistinctLocalizedText()
    {
        await using var pair = await PoolManager.GetServerClient();
        var values = pair.Server.ResolveDependency<IPrototypeManager>().Index<LocalizedDatasetPrototype>("PirateTraitorPrompts").Values;
        var loc = pair.Server.ResolveDependency<ILocalizationManager>();
        var cards = values.Select(id => loc.GetString(id)).ToArray();
        Assert.That(cards.Distinct().Count(), Is.EqualTo(26));
        foreach (var card in cards)
        {
            var message = loc.GetString("pirate-traitor-prompt", ("idea", card));
            Assert.That(message, Does.Contain(card));
        }
        await pair.CleanReturnAsync();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task OnlyAgentsWithAnUplinkGetOneOptionalPromptInTheirBriefing(bool giveUplink)
    {
        await using var pair = await PoolManager.GetServerClient(new PoolSettings { Dirty = true });
        var server = pair.Server;
        var map = await pair.CreateTestMap();
        await server.WaitAssertion(() =>
        {
            var (body, mind) = SpawnTraitor(server.EntMan, map.GridCoords);
            var ruleId = server.EntMan.Spawn(giveUplink ? "Traitor" : "TraitorReinforcement", MapCoordinates.Nullspace);
            var rule = server.EntMan.GetComponent<TraitorRuleComponent>(ruleId);
            Assert.That(server.System<TraitorRuleSystem>().MakeTraitor(body, rule), Is.True);
            Assert.That(server.System<SharedRoleSystem>().MindHasRole<TraitorRoleComponent>(mind, out var role), Is.True);
            var briefing = server.EntMan.GetComponent<RoleBriefingComponent>(role!.Value.Owner).Briefing.Id;
            var prompts = server.ProtoMan.Index<LocalizedDatasetPrototype>("PirateTraitorPrompts").Values;
            var matches = prompts.Count(id => briefing.Contains(
                Loc.GetString("pirate-traitor-prompt", ("idea", Loc.GetString(id)))));
            Assert.That(matches, Is.EqualTo(giveUplink ? 1 : 0));
            Assert.That(server.System<ReputationSystem>().GetMindReputation(mind), Is.EqualTo(giveUplink ? 0 : (int?) null));
        });
        await pair.CleanReturnAsync();
    }

    private static (EntityUid Body, Entity<ContractsComponent> Contracts) SpawnAgent(
        IEntityManager entities, EntityCoordinates coords)
    {
        var (body, mind) = SpawnTraitor(entities, coords);
        return (body, (mind, entities.EnsureComponent<ContractsComponent>(mind)));
    }

    private static (EntityUid Body, EntityUid Mind) SpawnTraitor(IEntityManager entities, EntityCoordinates coords)
    {
        var body = entities.SpawnAttachedTo("MobHuman", coords);
        var minds = entities.System<SharedMindSystem>();
        var mind = minds.CreateMind(null);
        minds.TransferTo(mind.Owner, body, mind: mind.Comp);
        var roles = entities.System<SharedRoleSystem>();
        roles.MindAddJobRole(mind.Owner, silent: true, jobPrototype: "Passenger");
        roles.MindAddRole(mind.Owner, "MindRoleTraitor", silent: true);
        return (body, mind.Owner);
    }
}
