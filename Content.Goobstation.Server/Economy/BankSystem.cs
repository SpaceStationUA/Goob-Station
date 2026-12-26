using System.Diagnostics.CodeAnalysis;
using Content.Goobstation.Shared.Economy;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Server._Pirate.Banking; // Pirate
using Content.Shared._Pirate.Banking; // Pirate
using Content.Shared.GameTicking;
using Content.Shared.Roles;
using Content.Shared.Roles.Jobs;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Server.Economy;

public sealed partial class BankSystem : EntitySystem
{
    [Dependency] private BankCardSystem _cards = default!; // Pirate
    [Dependency] private BankCartridgeSystem _wallet = default!; // Pirate
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private SharedIdCardSystem _idCard = default!;
    [Dependency] private SharedJobSystem _job = default!;

    public override void Initialize()
    {
        base.Initialize();

        // Pirate creates the account and PIN before the station enrolls its owner.
        SubscribeLocalEvent<PlayerSpawnCompleteEvent>(OnPlayerSpawnComplete, after: [typeof(BankCardSystem)]);
        SubscribeLocalEvent<PayrollBalanceChangedEvent>(OnBalanceChanged);
        SubscribeLocalEvent<BankCardComponent, ComponentShutdown>(OnCardShutdown);
    }

    private void OnPlayerSpawnComplete(PlayerSpawnCompleteEvent args)
    {
        if (args.JobId == null
            || !TryComp<StationEconomyComponent>(args.Station, out var economy)
            || !_idCard.TryFindIdCard(args.Mob, out var card)
            || !TryComp<BankCardComponent>(card, out var bank)
            || bank.AccountId is not { } number
            || !_cards.TryGetAccount(number, out var account)
            || account.NoSalary || account.CommandBudgetAccount)
            return;

        var profile = _proto.Index(economy.Profile);
        ProtoId<JobPrototype> job = args.JobId;
        // Pirate: jobs outside the station payroll keep their existing salary handler.
        if (GetPayrollDepartment(profile, job) is not { } department || !profile.DepartmentWages.ContainsKey(department))
            return;

        account.Job = job;
        account.Department = department;
        account.JobWeight = profile.JobWeights.GetValueOrDefault(job, profile.DefaultWeight);
        account.PayrollStation = args.Station;
        economy.Accounts[number] = account;
        account.Card = card.Owner;
        SyncFromCard((args.Station, economy), account);
    }

    private void OnBalanceChanged(PayrollBalanceChangedEvent args)
    {
        if (args.Account.PayrollStation is not { } uid || !TryComp<StationEconomyComponent>(uid, out var economy))
            return;

        var ev = new BankAccountChangedEvent((uid, economy), args.Account);
        RaiseLocalEvent(ref ev);
    }

    private void OnCardShutdown(Entity<BankCardComponent> ent, ref ComponentShutdown args)
    {
        if (TryGetAccount(ent.AsNullable(), out var account) && account.Card == ent.Owner)
            account.Card = null;
    }

    public ProtoId<DepartmentPrototype>? GetPayrollDepartment(PayrollProfilePrototype profile, ProtoId<JobPrototype> job)
    {
        if (profile.JobDepartments.TryGetValue(job, out var overridden))
            return overridden;

        if (_job.TryGetPrimaryDepartment(job, out var primary))
            return primary.ID;

        if (_job.TryGetDepartment(job, out var department))
            return department.ID;

        return null;
    }

    public void LinkCard(Entity<StationEconomyComponent> station, BankAccount account, EntityUid card)
    {
        // Pirate: reissuing a card also revokes the lost PDA's wallet session.
        if (!CanLinkCard(account, card))
            return;

        _wallet.UnlinkWallet(account);
        _cards.LinkCard(account, card);
        SyncFromCard(station, account);
    }

    public bool CanLinkCard(BankAccount account, EntityUid card) => _cards.CanLinkCard(account, card); // Pirate

    public void UnlinkCard(BankAccount account)
    {
        _wallet.UnlinkWallet(account); // Pirate
        _cards.UnlinkCard(account);
    }

    public void SyncFromCard(Entity<StationEconomyComponent> station, BankAccount account)
    {
        if (account.Card is not { } card || !TryComp<IdCardComponent>(card, out var id))
            return;

        var name = string.IsNullOrWhiteSpace(id.FullName) ? account.OwnerName : id.FullName;
        var title = account.JobTitle;
        var job = account.Job;

        // Pirate: a replacement ID must not change the employee's pay grade.
        if (account.Mind is { } owner && _job.MindTryGetJob(GetEntity(owner), out var role))
        {
            job = role.ID;
            title = id.JobPrototype == job ? id.LocalizedJobTitle ?? role.LocalizedName : role.LocalizedName;
        }

        if (name == account.OwnerName && title == account.JobTitle && job == account.Job)
            return;

        account.OwnerName = name;
        account.JobTitle = title;

        if (job is { } newJob && newJob != account.Job)
        {
            var profile = _proto.Index(station.Comp.Profile);
            account.Job = newJob;
            account.Department = GetPayrollDepartment(profile, newJob);
            account.JobWeight = profile.JobWeights.GetValueOrDefault(newJob, profile.DefaultWeight);
        }

        var ev = new BankAccountChangedEvent(station, account);
        RaiseLocalEvent(ref ev);
    }

    public bool TryGetAccount(Entity<BankCardComponent?> card, [NotNullWhen(true)] out BankAccount? account)
    {
        account = null;
        if (!Resolve(card, ref card.Comp, false)
            || card.Comp.AccountId is not { } number
            || !_cards.TryGetAccount(number, out var linked)
            || linked.PayrollStation == null
            || linked.Card != card.Owner)
            return false;

        account = linked;
        return true;
    }

    public bool TryGetAccount(EntityUid card, [NotNullWhen(true)] out BankAccount? account, [NotNullWhen(true)] out Entity<StationEconomyComponent>? station)
    {
        station = null;
        if (!TryGetAccount(card, out account)
            || account.PayrollStation is not { } uid
            || !TryComp<StationEconomyComponent>(uid, out var economy))
            return false;

        station = (uid, economy);
        return true;
    }

    public bool TryGetUserAccount(EntityUid user, [NotNullWhen(true)] out BankAccount? account, [NotNullWhen(true)] out Entity<StationEconomyComponent>? station, out EntityUid card)
    {
        account = null;
        station = null;
        card = EntityUid.Invalid;

        if (!_idCard.TryFindIdCard(user, out var id))
            return false;

        card = id;
        return TryGetAccount(id, out account, out station);
    }

    public bool TryGetAccount(Entity<StationEconomyComponent> station, int number, [NotNullWhen(true)] out BankAccount? account)
    {
        return station.Comp.Accounts.TryGetValue(number, out account);
    }

    public bool TryFindAccount(int number, [NotNullWhen(true)] out BankAccount? account, [NotNullWhen(true)] out Entity<StationEconomyComponent>? station)
    {
        var query = EntityQueryEnumerator<StationEconomyComponent>();
        while (query.MoveNext(out var uid, out var economy))
        {
            if (!economy.Accounts.TryGetValue(number, out account))
                continue;

            station = (uid, economy);
            return true;
        }

        account = null;
        station = null;
        return false;
    }

    // Pirate: all changes use the same freeze checks and transaction log as fines and the wallet.
    public bool ChangeBalance(Entity<StationEconomyComponent> station, BankAccount account, int amount,
        string description, BankTransactionType type = BankTransactionType.Deposit)
    {
        return account.PayrollStation == station.Owner
               && _cards.TryChangeBalance(account.Number, amount, type, description);
    }

    public bool TryWithdraw(Entity<StationEconomyComponent> station, BankAccount account, int amount,
        string description, BankTransactionType type = BankTransactionType.Purchase)
    {
        return amount > 0 && ChangeBalance(station, account, -amount, description, type);
    }
}

[ByRefEvent]
public readonly record struct BankAccountChangedEvent(Entity<StationEconomyComponent> Station, BankAccount Account);
