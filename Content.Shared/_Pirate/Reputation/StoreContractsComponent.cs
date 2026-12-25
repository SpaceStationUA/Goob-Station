using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Reputation;

/// <summary>
/// Ties a store entity (pda or uplink implant) to a mind's <see cref="ContractsComponent"/>.
/// Limits what it can buy with <c>ReputationCondition</c>.
/// </summary>
[RegisterComponent, NetworkedComponent, Access(typeof(ReputationSystem))]
[AutoGenerateComponentState]
public sealed partial class StoreContractsComponent : Component
{
    [DataField, AutoNetworkedField]
    public EntityUid? Mind;

    /// <summary>
    /// Action given for uplink implants.
    /// </summary>
    [DataField]
    public EntProtoId Action = "ActionOpenContractsImplant";

    [DataField, AutoNetworkedField]
    public EntityUid? ActionId;
}

/// <summary>
/// Stores without contracts ignore reputation. An unbound agent store must still reject a requirement of zero.
/// </summary>
[Serializable, NetSerializable]
public readonly record struct StoreReputation(bool UsesContracts, int? Value)
{
    public bool Allows(int? required) => !UsesContracts || required == null || Value >= required;
}
