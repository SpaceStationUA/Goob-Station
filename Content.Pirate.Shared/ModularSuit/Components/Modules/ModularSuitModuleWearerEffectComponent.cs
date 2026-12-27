using Robust.Shared.Prototypes;

namespace Content.Pirate.Shared.ModularSuit;

[RegisterComponent]
public sealed partial class ModularSuitModuleWearerEffectComponent : Component
{
    [DataField(required: true)]
    public ComponentRegistry? ActiveComponents { get; set; }

    [DataField]
    public LocId? ConflictMessage;

    // Only revoke the instances this module granted, even if another effect replaced them.
    public EntityUid? GrantedTo;
    public readonly List<IComponent> GrantedComponents = new();

    /// <summary>
    /// A specific field if you need to return a specific state to an existing component.
    /// </summary>
    [DataField]
    public ComponentRegistry? ReturnedComponents { get; set; }
}
