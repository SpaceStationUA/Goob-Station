// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Objectives.Systems;
using Content.Server._Pirate.StationRadio.Systems;
using Content.Server.Cargo.Components;
using Content.Server.Objectives.Systems;
using Content.Server.Shuttles.Components;
using Content.Server.Station.Systems;
using Content.Shared._Pirate.Reputation;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared.Cargo.Components;
using Content.Shared.Examine;
using Content.Shared.Ghost;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Popups;
using Content.Shared.Power.EntitySystems;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Objectives.Operations;

[RegisterComponent]
public sealed partial class FieldOperationComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Equipment;

    [DataField]
    public bool Trade;

    public EntityUid? Issued;
    public EntityUid? Agent;
    public EntityUid? Station;
}

[RegisterComponent]
public sealed partial class OperationEquipmentComponent : Component
{
    public EntityUid? Contract;
}

[RegisterComponent]
public sealed partial class ContractAdvertComponent : Component
{
    public int Broadcasts;
    public TimeSpan NextCredit;
}

[ByRefEvent]
public readonly record struct ContractBroadcastEvent(EntityUid Station, EntityUid Player);

/// <summary>
/// Pirate issues objective supplies on acceptance, so multiple uplinks cannot duplicate them.
/// Both missions belong to the original mind and station even if the equipment changes hands.
/// </summary>
public sealed partial class FieldOperationSystem : EntitySystem
{
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly StationRadioReceiverSystem _radio = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly StationSystem _stations = default!;
    [Dependency] private readonly CodeConditionSystem _code = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly ContractObjectiveSystem _contracts = default!;
    [Dependency] private readonly ReputationSystem _reputation = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FieldOperationComponent, RequirementCheckEvent>(OnCheck);
        SubscribeLocalEvent<FieldOperationComponent, ContractTakenEvent>(OnTaken);
        SubscribeLocalEvent<FieldOperationComponent, ContractFailedEvent>(OnFailed);
        SubscribeLocalEvent<OperationEquipmentComponent, EntityTerminatingEvent>(OnLost);
        SubscribeLocalEvent<ContractAdvertComponent, ContractBroadcastEvent>(OnBroadcast);
        SubscribeLocalEvent<ContractAdvertComponent, ExaminedEvent>(OnExamineDisc);
        InitializeTrade();
    }

    private void OnCheck(Entity<FieldOperationComponent> ent, ref RequirementCheckEvent args)
    {
        if (args.Cancelled)
            return;

        if (args.Mind.OwnedEntity is not { } body || HasComp<GhostComponent>(body) ||
            _stations.GetOwningStation(body) is not { } station ||
            !(ent.Comp.Trade ? HasRoute(station) : HasStudio(station)))
        {
            args.Cancelled = true;
            return;
        }

        foreach (var existing in args.Mind.Objectives)
        {
            if (TryComp<FieldOperationComponent>(existing, out var other) && other.Trade == ent.Comp.Trade)
                args.Cancelled = true;
        }
    }

    private bool HasStudio(EntityUid station)
    {
        var decks = EntityQueryEnumerator<VinylPlayerComponent>();
        while (decks.MoveNext(out var uid, out var deck))
        {
            // The original mapped turntables also accept CDs via Vinyl.
            // AllowLocalPlayback decks refresh Standalone only when starting a new track.
            if ((deck.AllowLocalPlayback || !deck.Standalone) && !HasComp<RadioRigComponent>(uid) &&
                _power.IsPowered(uid) && _stations.GetOwningStation(uid) == station &&
                _radio.TryGetLinkedPoweredServer(uid, out var server) && _stations.GetOwningStation(server) == station)
                return true;
        }
        return false;
    }

    // The mapped trade outpost is a station grid. Other stations may have their own outposts.
    private bool IsTradeGrid(EntityUid? grid, EntityUid? station)
        => station != null && HasComp<TradeStationComponent>(grid) && _stations.GetOwningStation(grid) == station;

    private bool HasRoute(EntityUid station)
    {
        var ships = EntityQueryEnumerator<CargoShuttleComponent, ShuttleComponent>();
        while (ships.MoveNext(out var ship, out _, out var shuttle))
        {
            if (!shuttle.Enabled || _stations.GetOwningStation(ship) != station)
                continue;

            var pallets = EntityQueryEnumerator<CargoPalletComponent, TransformComponent>();
            while (pallets.MoveNext(out _, out var pad, out var xf))
            {
                if (xf.Anchored && pad.PalletType != 0 && IsTradeGrid(xf.GridUid, station))
                    return true;
            }
            break;
        }
        return false;
    }

    private void OnTaken(Entity<FieldOperationComponent> ent, ref ContractTakenEvent args)
    {
        if (ent.Comp.Issued != null || args.Mind.Comp.OwnedEntity is not { } body)
            return;

        var item = SpawnNextToOrDrop(ent.Comp.Equipment, body);
        ent.Comp.Agent = args.Mind.Owner;
        ent.Comp.Station = _stations.GetOwningStation(body);
        ent.Comp.Issued = item;
        Comp<OperationEquipmentComponent>(item).Contract = ent.Owner;
        _hands.PickupOrDrop(body, item);
    }

    private Entity<FieldOperationComponent>? ActiveJob(EntityUid item)
    {
        if (!TryComp<OperationEquipmentComponent>(item, out var tool) || tool.Contract is not { } objective ||
            TerminatingOrDeleted(objective) || !TryComp<FieldOperationComponent>(objective, out var job) ||
            job.Issued != item || job.Agent is not { } agent || TerminatingOrDeleted(agent) ||
            !TryComp<MindComponent>(agent, out var mind) || !mind.Objectives.Contains(objective) ||
            _code.IsCompleted(objective))
            return null;
        return (objective, job);
    }

    private void OnFailed(Entity<FieldOperationComponent> ent, ref ContractFailedEvent args)
    {
        var item = ent.Comp.Issued;
        ent.Comp.Issued = null;
        if (item is not { } uid || TerminatingOrDeleted(uid))
            return;

        if (TryComp<TradeTakeoverBeaconComponent>(uid, out var beacon) && beacon.End != null)
            Announce(ent.Comp, Loc.GetString("pirate-contract-trade-stop"));
        QueueDel(uid);
    }

    private void OnLost(Entity<OperationEquipmentComponent> ent, ref EntityTerminatingEvent args)
    {
        if (ActiveJob(ent.Owner) is not { } job)
            return;

        if (TryComp<TradeTakeoverBeaconComponent>(ent, out var beacon) && beacon.End != null)
            Announce(job.Comp, Loc.GetString("pirate-contract-trade-stop"));
        _contracts.TryFailContract(job.Owner);
    }

    // Omu's roleplay objective becomes a measurable contract. The host may play it for the agent.
    private void OnBroadcast(Entity<ContractAdvertComponent> ent, ref ContractBroadcastEvent args)
    {
        if (ActiveJob(ent.Owner) is not { } job || job.Comp.Station != args.Station)
            return;

        if (_timing.CurTime < ent.Comp.NextCredit)
        {
            _popup.PopupEntity(Loc.GetString("pirate-contract-disc-wait"), args.Player);
            return;
        }

        ent.Comp.NextCredit = _timing.CurTime + TimeSpan.FromMinutes(1);
        ent.Comp.Broadcasts++;
        if (ent.Comp.Broadcasts == 3)
        {
            _code.SetCompleted(job.Owner);
            // The presenter may be someone else. Settle the original agent's exact contract.
            _reputation.TryCompleteContractForObjective(job.Comp.Agent, job.Owner);
        }

        _popup.PopupEntity(Loc.GetString("pirate-contract-disc-progress", ("count", ent.Comp.Broadcasts)), args.Player);
    }

    private void OnExamineDisc(Entity<ContractAdvertComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("pirate-contract-disc-examine", ("count", ent.Comp.Broadcasts)));
    }
}
