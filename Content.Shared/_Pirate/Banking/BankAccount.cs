using Content.Shared.Roles;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Banking;

[DataDefinition]
public sealed partial class BankAccount
{
    [DataField]
    public int AccountId;
    [DataField]
    public int AccountPin;
    [DataField]
    public int Balance;
    [DataField]
    public bool CommandBudgetAccount;
    [DataField]
    public NetEntity? Mind;
    [DataField]
    public string Name = string.Empty;

    [DataField]
    public NetEntity? CartridgeUid;

    [DataField]
    public bool Arrested;

    // Flat-balance accounts never earn salary, even if the mind keeps its previous job.
    [DataField]
    public bool NoSalary;

    public List<BankTransaction> Transactions = new();

    // The station payroll indexes the same account that the wallet and ID use.
    public int Number => AccountId;
    public string OwnerName { get => Name; set => Name = value; }
    public EntityUid? PayrollStation;
    public EntityUid? Card;
    public string JobTitle = string.Empty;
    public ProtoId<JobPrototype>? Job;
    public ProtoId<DepartmentPrototype>? Department;
    public float PayMultiplier = 1f;
    public float JobWeight = 1f;
    public int LastPaycheck;

    public BankAccount(int accountId, int balance)
    {
        AccountId = accountId;
        Balance = balance;
        AccountPin = System.Random.Shared.Next(1000, 10000);
    }
}
