// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Banking;
using Content.Server._Pirate.Objectives.Components;
using Content.Shared._Pirate.Banking;
using Content.Shared._Pirate.Reputation;
using Content.Shared.Cargo.Components;
using Content.Shared.Ghost;
using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.Objectives.Components;
using Content.Shared.Stacks;
using Robust.Shared.Containers;

namespace Content.Server._Pirate.Objectives.Operations;

[RegisterComponent]
public sealed partial class FortuneConditionComponent : Component
{
    [DataField(required: true)]
    public int Target;

    public EntityUid? OwnerMind;
    public long InitialCash;
    public int? AccountId;
    public int FirstTransaction;
    public bool Claimed;
}

/// <summary>
/// ADT's wealth objective, measured from assignment (thief) or acceptance (agent).
/// Use the personal ledger rather than the balance of whatever card is currently worn.
/// </summary>
public sealed class FortuneConditionSystem : EntitySystem
{
    [Dependency] private readonly BankCardSystem _bank = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<FortuneConditionComponent, RequirementCheckEvent>(OnCheck);
        SubscribeLocalEvent<FortuneConditionComponent, ObjectiveAfterAssignEvent>(OnAssigned);
        SubscribeLocalEvent<FortuneConditionComponent, ContractTakenEvent>(OnTaken);
        SubscribeLocalEvent<FortuneConditionComponent, ContractCompletedEvent>(OnCompleted);
        SubscribeLocalEvent<FortuneConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    private void OnCheck(Entity<FortuneConditionComponent> ent, ref RequirementCheckEvent args)
    {
        if (args.Mind.OwnedEntity is not { } body || HasComp<GhostComponent>(body))
            args.Cancelled = true;

        // Two simultaneous offers must not pay twice for the same fortune.
        foreach (var other in args.Mind.Objectives)
        {
            if (other != ent.Owner && HasComp<FortuneConditionComponent>(other))
                args.Cancelled = true;
        }
    }

    private void OnAssigned(Entity<FortuneConditionComponent> ent, ref ObjectiveAfterAssignEvent args)
    {
        if (!HasComp<ContractObjectiveComponent>(ent))
            Start(ent.Comp, args.MindId, args.Mind);
    }

    private void OnTaken(Entity<FortuneConditionComponent> ent, ref ContractTakenEvent args)
        => Start(ent.Comp, args.Mind.Owner, args.Mind.Comp);

    private void Start(FortuneConditionComponent condition, EntityUid mindId, MindComponent mind)
    {
        condition.OwnerMind = mindId;
        condition.InitialCash = mind.OwnedEntity is { } body ? CountCash(body) : 0;
        if (_bank.GetPersonalAccount(mindId) is { } account)
        {
            condition.AccountId = account.AccountId;
            condition.FirstTransaction = account.Transactions.Count;
        }
    }

    private void OnCompleted(Entity<FortuneConditionComponent> ent, ref ContractCompletedEvent args)
        => ent.Comp.Claimed = true;

    private void OnProgress(Entity<FortuneConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        var condition = ent.Comp;
        args.Progress = 0f;
        if (condition.OwnerMind != args.MindId || condition.Target <= 0)
            return;

        if (condition.Claimed)
        {
            args.Progress = 1f;
            return;
        }

        if (args.Mind.OwnedEntity is not { } body || HasComp<GhostComponent>(body))
            return;

        var gain = CountCash(body) - condition.InitialCash;
        if (_bank.GetPersonalAccount(args.MindId) is { } account)
        {
            // Opening balances are not ledger entries. Deposits and withdrawals offset the
            // corresponding change in carried cash. Exclude gifts and mission bonuses.
            var first = account.AccountId == condition.AccountId ? condition.FirstTransaction : 0;
            for (var i = first; i < account.Transactions.Count; i++)
            {
                var entry = account.Transactions[i];
                if (entry.Amount > 0 && entry.Type is BankTransactionType.Transfer or BankTransactionType.Adjustment)
                    continue;
                gain += entry.Amount;
            }
        }

        // Round-end scoring awards full credit above 0.99, even before the uplink's 0.999 threshold.
        args.Progress = gain >= condition.Target ? 1f : Math.Clamp((float) gain / condition.Target, 0f, 0.99f);
    }

    private long CountCash(EntityUid body)
    {
        var total = 0L;
        var pending = new Stack<EntityUid>();
        pending.Push(body);
        while (pending.TryPop(out var uid))
        {
            if (!TryComp<ContainerManagerComponent>(uid, out var manager))
                continue;

            foreach (var container in manager.Containers.Values)
            {
                foreach (var item in container.ContainedEntities)
                {
                    if (TerminatingOrDeleted(item) || HasComp<MobStateComponent>(item))
                        continue;
                    if (HasComp<CashComponent>(item) && TryComp<StackComponent>(item, out var stack))
                        total += _stacks.GetCount((item, stack));
                    if (HasComp<ContainerManagerComponent>(item))
                        pending.Push(item);
                }
            }
        }

        return total;
    }
}
