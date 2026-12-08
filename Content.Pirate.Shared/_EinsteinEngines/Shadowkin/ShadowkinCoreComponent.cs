using Robust.Shared.GameStates;

namespace Content.Shared.Shadowkin;

/// <summary>
/// Ported from Starlight's OrganShadekinCoreComponent.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ShadowkinCoreComponent : Component
{
    /// <summary>
    /// Whether the core is damaged. Cores start intact and become damaged when removed.
    /// </summary>
    [DataField, AutoNetworkedField]
    public bool Damaged;

    [DataField]
    public double DamagedPrice = 200;

    [DataField]
    public double UndamagedPrice = 50000;
}
