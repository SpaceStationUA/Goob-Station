using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.ModularSuit;

[RegisterComponent]
public sealed partial class ModularSuitPreassembledComponent : Component
{
    [DataField(required: true)]
    public List<EntProtoId> Modules = new();

    // Storage is added only after the storage module is installed.
    [DataField]
    public List<EntProtoId> StoredItems = new();
}
