using Content.Shared._Pirate.Objectives.Systems;
using Content.Shared.Implants.Components;
using Content.Shared.Mind;
using Content.Shared.Mind.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Objectives.Systems;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Shared._Pirate.Reputation;

public sealed class ReputationSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedContractObjectiveSystem _contract = default!;
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedObjectivesSystem _objectives = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    private List<ReputationLevelPrototype> _levels = new();
    public IReadOnlyList<ReputationLevelPrototype> AllLevels => _levels;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StoreContractsComponent, ComponentInit>(OnStoreInit);
        SubscribeLocalEvent<StoreContractsComponent, ComponentShutdown>(OnStoreShutdown);

        SubscribeLocalEvent<ContractsComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<ContractsComponent, EntityUnpausedEvent>(OnUnpaused);
        Subs.BuiEvents<StoreContractsComponent>(ContractsUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnUIOpened);
            subs.Event<ContractsAcceptMessage>(OnAcceptMessage);
            subs.Event<ContractsCompleteMessage>(OnCompleteMessage);
            subs.Event<ContractsRejectMessage>(OnRejectMessage);
            subs.Event<ContractsAbandonMessage>(OnAbandonMessage);
        });

        SubscribeLocalEvent<PrototypesReloadedEventArgs>(OnPrototypesReloaded);

        CacheLevels();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (_net.IsClient) // only server does the rng
            return;

        var query = EntityQueryEnumerator<ContractsComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            PickOfferings((uid, comp));
        }
    }

    #region Event Handlers

    private void OnStoreInit(Entity<StoreContractsComponent> ent, ref ComponentInit args)
    {
        _ui.SetUi(ent.Owner, ContractsUiKey.Key, new InterfaceData("ContractsBUI"));
    }

    private void OnStoreShutdown(Entity<StoreContractsComponent> ent, ref ComponentShutdown args)
    {
        if (GetContracts(ent.Comp.Mind) is not {} contracts)
            return;

        // A mind can have both a PDA and an uplink implant. Losing one store
        // should not invalidate contracts that remain available through the other.
        contracts.Comp.Stores.Remove(ent.Owner);
        if (contracts.Comp.Stores.Count != 0)
            return;

        // if the PDA is cremated or eaten by a singulo or something,
        // delete all the offerings and fail the active contracts
        for (var i = 0; i < contracts.Comp.Offerings.Count; i++)
        {
            Del(contracts.Comp.Offerings[i]);
            contracts.Comp.Offerings[i] = null;
            contracts.Comp.OfferingSlots[i] = new OfferingSlot();
        }

        // Failing a contract clears its slot and can change the remaining objectives.
        foreach (var obj in contracts.Comp.Objectives.ToArray())
        {
            if (obj is {} objective)
                TryFailContract(contracts, objective);
        }

        Dirty(contracts);
    }

    private void OnMapInit(Entity<ContractsComponent> ent, ref MapInitEvent args)
    {
        // creates the slots for fresh pdas
        UpdateLevel(ent);
        PickOfferings(ent);
    }

    private void OnUnpaused(Entity<ContractsComponent> ent, ref EntityUnpausedEvent args)
    {
        for (var i = 0; i < ent.Comp.Slots.Count; i++)
        {
            var slot = ent.Comp.Slots[i];
            slot.NextUnlock += args.PausedTime;
            ent.Comp.Slots[i] = slot;
        }

        for (var i = 0; i < ent.Comp.OfferingSlots.Count; i++)
        {
            var slot = ent.Comp.OfferingSlots[i];
            slot.NextUnlock += args.PausedTime;
            ent.Comp.OfferingSlots[i] = slot;
        }
        Dirty(ent);
    }

    private void OnUIOpened(Entity<StoreContractsComponent> ent, ref BoundUIOpenedEvent args)
    {
        UpdateStoreUI(ent);
    }

    private void OnAcceptMessage(Entity<StoreContractsComponent> ent, ref ContractsAcceptMessage args)
    {
        if (GetContracts(ent.Comp.Mind) is {} contracts)
            TryAcceptContract(contracts, args.Index);
    }

    private void OnCompleteMessage(Entity<StoreContractsComponent> ent, ref ContractsCompleteMessage args)
    {
        if (GetContracts(ent.Comp.Mind) is {} contracts)
            TryCompleteContract(contracts, args.Index);
    }

    private void OnRejectMessage(Entity<StoreContractsComponent> ent, ref ContractsRejectMessage args)
    {
        if (GetContracts(ent.Comp.Mind) is {} contracts)
            TryRejectOffering(contracts, args.Index);
    }

    private void OnAbandonMessage(Entity<StoreContractsComponent> ent, ref ContractsAbandonMessage args)
    {
        if (GetContracts(ent.Comp.Mind) is {} contracts)
            TryAbandonContract(contracts, args.Index);
    }

    #endregion

    #region Public API

    /// <summary>
    /// Bind the uplink to the mind, preserving its contracts if an uplink is reissued.
    /// </summary>
    public void AddContracts(EntityUid mob, EntityUid? pda)
    {
        if (_mind.GetMind(mob) is not {} mindId)
            return;

        var contracts = EnsureComp<ContractsComponent>(mindId);
        PickOfferings((mindId, contracts));

        if (pda is {} uid)
        {
            var store = EnsureComp<StoreContractsComponent>(uid);
            SetStoreMind((uid, store), mindId);
            return;
        }

        if (!TryComp<ImplantedComponent>(mob, out var implanted))
            return;

        foreach (var implant in implanted.ImplantContainer.ContainedEntities)
        {
            if (TryComp<StoreContractsComponent>(implant, out var store))
                SetStoreMind((implant, store), mindId);
        }
    }

    public void ToggleUI(EntityUid user, EntityUid store)
    {
        _ui.TryToggleUi(store, ContractsUiKey.Key, user);
    }

    private void UpdateStoreUI(EntityUid uid)
    {
        if (!TryComp<StoreContractsComponent>(uid, out var store) ||
            GetContracts(store.Mind) is not {} contracts)
        {
            return;
        }

        var comp = contracts.Comp;
        var level = comp.CurrentLevel?.Name.Id;
        var state = new ContractsState(
            comp.Reputation,
            level,
            new List<ContractSlot>(comp.Slots),
            new List<OfferingSlot>(comp.OfferingSlots));
        _ui.SetUiState(uid, ContractsUiKey.Key, state);
    }

    private void UpdateUI(Entity<ContractsComponent> ent)
    {
        foreach (var store in ent.Comp.Stores)
        {
            UpdateStoreUI(store);
        }
    }

    /// <summary>
    /// Pick new offerings for open offering slots.
    /// </summary>
    public void PickOfferings(Entity<ContractsComponent> ent)
    {
        if (!TryComp<MindComponent>(ent, out var mind))
            return;

        if (ent.Comp.CurrentLevel is not {} level)
            return;

        var difficulty = level.MaxDifficulty;
        var groups = level.OfferingGroups;
        for (var i = 0; i < ent.Comp.OfferingSlots.Count; i++)
        {
            // can't add a new offering yet
            if (ent.Comp.Offerings[i] != null || IsLocked(ent.Comp.OfferingSlots[i].NextUnlock))
                continue;

            if (_objectives.GetRandomObjective(ent.Owner, mind, groups, difficulty) is not {} objective)
            {
                // prevent spinlock
                ent.Comp.OfferingSlots[i] = new OfferingSlot
                {
                    NextUnlock = _timing.CurTime + ent.Comp.AcceptDelay
                };
                Dirty(ent);
                UpdateUI(ent);
                continue;
            }

            ent.Comp.Offerings[i] = objective;
            ent.Comp.OfferingSlots[i] = new OfferingSlot
            {
                Title = _contract.ContractName(objective),
                Icon = Comp<ObjectiveComponent>(objective).Icon
            };
            Dirty(ent);
            UpdateUI(ent);
        }
    }

    /// <summary>
    /// Try to take a new contract by adding an existing objective entity.
    /// </summary>
    public bool TryTakeContract(Entity<ContractsComponent> ent, EntityUid objective)
    {
        if (!TryComp<MindComponent>(ent, out var mind) ||
            FindOpenSlot(ent) is not {} index)
        {
            return false;
        }

        // Offers can outlive their crew-count, objective-limit, or blacklist requirements.
        // Recheck before adding the objective or paying a non-refundable advance.
        var requirements = new RequirementCheckEvent(ent.Owner, mind);
        RaiseLocalEvent(objective, ref requirements);
        if (requirements.Cancelled)
            return false;

        _mind.AddObjective(ent.Owner, mind, objective);

        ent.Comp.Objectives[index] = objective;
        var slot = ent.Comp.Slots[index];
        slot.ObjectiveTitle = _contract.ContractName(objective);
        slot.Icon = Comp<ObjectiveComponent>(objective).Icon;
        slot.Abandonable = _contract.CanAbandon(objective);
        ent.Comp.Slots[index] = slot;
        Dirty(ent);

        var ev = new ContractTakenEvent(ent, (ent.Owner, mind));
        RaiseLocalEvent(objective, ref ev);
        return true;
    }

    public bool TryAcceptContract(Entity<ContractsComponent> ent, int i)
    {
        if (i < 0 || i >= ent.Comp.Offerings.Count)
            return false;

        if (ent.Comp.Offerings[i] is not {} objective || !TryTakeContract(ent, objective))
            return false;

        ent.Comp.Offerings[i] = null;
        ent.Comp.OfferingSlots[i] = new OfferingSlot
        {
            NextUnlock = _timing.CurTime + ent.Comp.AcceptDelay
        };
        Dirty(ent);
        UpdateUI(ent);
        return true;
    }


    /// <summary>Claim a specific active objective without relying on a client slot index.</summary>
    public bool TryCompleteContractForObjective(EntityUid? mind, EntityUid objective)
    {
        return GetContracts(mind) is { } contracts &&
               FindContract(contracts, objective) is { } index &&
               TryCompleteContract(contracts, index);
    }

    /// <summary>
    /// If a contract's objective is complete, pays out etc and removes it.
    /// </summary>
    public bool TryCompleteContract(Entity<ContractsComponent> ent, int index)
    {
        if (index < 0 ||
            index >= ent.Comp.Slots.Count ||
            ent.Comp.Objectives[index] is not {} objective ||
            !TryComp<MindComponent>(ent, out var mind) ||
            !_objectives.IsCompleted(objective, (ent.Owner, mind)))
        {
            return false;
        }

        var ev = new ContractCompletedEvent(ent);
        RaiseLocalEvent(objective, ref ev);

        ClearSlot(ent, index, ent.Comp.CompleteDelay);
        return true;
    }

    public bool TryRejectOffering(Entity<ContractsComponent> ent, int index)
    {
        if (index < 0 ||
            index >= ent.Comp.OfferingSlots.Count ||
            ent.Comp.Offerings[index] is not {} objective)
        {
            return false;
        }

        ent.Comp.Offerings[index] = null;
        ent.Comp.OfferingSlots[index] = new OfferingSlot
        {
            Title = null,
            NextUnlock = _timing.CurTime + ent.Comp.RejectDelay
        };
        Dirty(ent);
        UpdateUI(ent);
        Del(objective);
        return true;
    }

    // Completed and prepaid contracts cannot be abandoned.
    public bool TryAbandonContract(Entity<ContractsComponent> ent, int index)
    {
        if (index < 0 ||
            index >= ent.Comp.Slots.Count ||
            ent.Comp.Objectives[index] is not {} objective ||
            !TryComp<MindComponent>(ent, out var mind) ||
            _objectives.IsCompleted(objective, (ent.Owner, mind)) ||
            !_contract.CanAbandon(objective))
        {
            return false;
        }

        return TryFailContract(ent, objective);
    }

    public bool TryFailContract(Entity<ContractsComponent> ent, EntityUid objective)
    {
        if (FindContract(ent, objective) is not {} index)
            return false;

        ContractFailed(ent, objective);
        ClearSlot(ent, index, ent.Comp.CompleteDelay);
        return true;
    }

    /// <summary>
    /// Get the contracts for a mind, if it exists.
    /// </summary>
    public Entity<ContractsComponent>? GetContracts(EntityUid? mindId)
    {
        if (mindId is not {} mind)
            return null;

        if (!TryComp<ContractsComponent>(mind, out var comp))
            return null;

        return (mind, comp);
    }

    /// <summary>
    /// Gets the reputation for a mind, null if it had no <see cref="ContractsComponent"/>.
    /// </summary>
    public int? GetMindReputation(EntityUid? mindId)
    {
        return GetContracts(mindId)?.Comp.Reputation;
    }

    /// <summary>
    /// Capture the same purchase rules for the open catalogue and for server-side validation.
    /// A borrowed uplink's owner may be outside the viewer's PVS.
    /// </summary>
    public StoreReputation GetStoreReputation(EntityUid uid)
    {
        if (!TryComp<StoreContractsComponent>(uid, out var store))
            return default;

        return new StoreReputation(true, GetMindReputation(store.Mind));
    }

    public void SetStoreMind(Entity<StoreContractsComponent> ent, EntityUid? mind)
    {
        if (ent.Comp.Mind == mind)
            return;

        if (GetContracts(ent.Comp.Mind) is {} oldContracts)
            oldContracts.Comp.Stores.Remove(ent.Owner);

        ent.Comp.Mind = mind;
        Dirty(ent);

        var ev = new StoreContractsMindChangedEvent(mind);
        RaiseLocalEvent(ent.Owner, ref ev);

        if (GetContracts(mind) is {} contracts)
            contracts.Comp.Stores.Add(ent.Owner);
    }

    public bool GiveMindReputation(EntityUid mindId, int amount)
    {
        return amount != 0 &&
            GetContracts(mindId) is {} contracts &&
            GiveReputation(contracts, amount);
    }

    public bool GiveReputation(Entity<ContractsComponent> ent, int amount)
    {
        if (amount == 0)
            return false;

        var previous = ent.Comp.Reputation;
        ent.Comp.Reputation = Math.Clamp(previous + amount, 0, 100);
        Dirty(ent);
        UpdateLevel(ent);
        if (previous != ent.Comp.Reputation)
        {
            var ev = new ReputationChangedEvent();
            RaiseLocalEvent(ent.Owner, ref ev);
        }

        return true;
    }

    /// <summary>
    /// Gets the level prototype for a given reputation.
    /// </summary>
    public ReputationLevelPrototype? GetLevel(int rep)
    {
        foreach (var proto in _levels)
        {
            if (rep >= proto.Reputation)
                return proto;
        }

        return null;
    }

    #endregion

    private bool IsLocked(TimeSpan? nextUnlock)
    {
        return nextUnlock is {} unlock && _timing.CurTime < unlock;
    }

    private int? FindOpenSlot(Entity<ContractsComponent> ent)
    {
        for (var i = 0; i < ent.Comp.Slots.Count; i++)
        {
            if (ent.Comp.Objectives[i] != null)
                continue;

            if (IsLocked(ent.Comp.Slots[i].NextUnlock))
                continue;

            return i;
        }

        return null;
    }

    private int? FindContract(Entity<ContractsComponent> ent, EntityUid objective)
    {
        for (var i = 0; i < ent.Comp.Slots.Count; i++)
        {
            if (ent.Comp.Objectives[i] == objective)
                return i;
        }

        return null;
    }

    private void ClearSlot(Entity<ContractsComponent> ent, int index, TimeSpan delay)
    {
        // old objective is intentionally not deleted, objective stays in the character menu for your greentextful glory / redtextful shame
        ent.Comp.Objectives[index] = null;
        ent.Comp.Slots[index] = new ContractSlot()
        {
            NextUnlock = _timing.CurTime + delay
        };
        Dirty(ent);
        UpdateUI(ent);
    }

    private void UpdateLevel(Entity<ContractsComponent> ent)
    {
        var old = ent.Comp.CurrentLevel;
        ent.Comp.CurrentLevel = GetLevel(ent.Comp.Reputation);
        UpdateContractSlots(ent);
        UpdateOfferingSlots(ent);
    }

    private void UpdateContractSlots(Entity<ContractsComponent> ent)
    {
        var oldSlots = ent.Comp.Slots.Count;
        var newSlots = ent.Comp.CurrentLevel?.MaxContracts ?? 0;
        if (oldSlots == newSlots)
            return;

        if (newSlots > oldSlots)
        {
            // levelling up, add new slot(s)
            for (var i = oldSlots; i < newSlots; i++)
            {
                ent.Comp.Objectives.Add(null);
                ent.Comp.Slots.Add(new ContractSlot());
            }
        }
        else
        {
            // this should never happen but removing objectives just incase
            for (var i = oldSlots; i > newSlots; i--)
            {
                var j = i - 1;
                var objective = ent.Comp.Objectives[j];
                ContractFailed(ent, objective);
                ent.Comp.Objectives.RemoveAt(j);
                ent.Comp.Slots.RemoveAt(j);
            }
        }
        Dirty(ent);
        UpdateUI(ent);
    }

    private void UpdateOfferingSlots(Entity<ContractsComponent> ent)
    {
        var oldSlots = ent.Comp.OfferingSlots.Count;
        var newSlots = ent.Comp.CurrentLevel?.MaxOfferings ?? 0;
        if (oldSlots == newSlots)
            return;

        if (newSlots > oldSlots)
        {
            // levelling up, add new slot(s)
            for (var i = oldSlots; i < newSlots; i++)
            {
                ent.Comp.Offerings.Add(null);
                ent.Comp.OfferingSlots.Add(new OfferingSlot());
            }
        }
        else
        {
            // this should never happen but removing objectives just incase
            for (var i = oldSlots; i > newSlots; i--)
            {
                var j = i - 1;
                var objective = ent.Comp.Offerings[j];
                Del(objective);
                ent.Comp.Offerings.RemoveAt(j);
                ent.Comp.OfferingSlots.RemoveAt(j);
            }
        }
        Dirty(ent);
        UpdateUI(ent);
    }

    private void ContractFailed(Entity<ContractsComponent> ent, EntityUid? uid)
    {
        if (uid is not {} objective)
            return;

        if (!TryComp<MindComponent>(ent, out var mind))
            return;

        var ev = new ContractFailedEvent(ent);
        RaiseLocalEvent(objective, ref ev);
        _mind.TryRemoveObjective((ent.Owner, mind), objective);
    }

    private void OnPrototypesReloaded(PrototypesReloadedEventArgs args)
    {
        if (!args.WasModified<ReputationLevelPrototype>())
            return;

        CacheLevels();
    }

    private void CacheLevels()
    {
        _levels.Clear();
        foreach (var proto in _proto.EnumeratePrototypes<ReputationLevelPrototype>())
        {
            _levels.Add(proto);
        }
        // sort levels by their reputation requirement, descending
        // this allows GetLevel to work
        _levels.Sort((a, b) => (b.Reputation.CompareTo(a.Reputation)));
    }
}
