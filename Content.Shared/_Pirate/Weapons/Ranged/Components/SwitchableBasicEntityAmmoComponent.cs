// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Weapons.Ranged.Components;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Weapons.Ranged.Components;

/// <summary>
/// Ammo provider with several independently recharging basic ammo pools.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
public sealed partial class SwitchableBasicEntityAmmoComponent : Component
{
    [DataField(required: true)]
    public List<SwitchableAmmoMode> Modes = new();

    [DataField, AutoNetworkedField]
    public int CurrentMode;

    [DataField, AutoNetworkedField]
    public List<int> Counts = new();

    [DataField, AutoNetworkedField]
    public List<TimeSpan> NextRecharge = new();

    [DataField]
    public SoundSpecifier SwitchSound = new SoundPathSpecifier("/Audio/Weapons/Guns/Misc/selector.ogg");

    [DataField]
    public bool ShowExamineText = true;
}

[DataDefinition]
public sealed partial class SwitchableAmmoMode
{
    [DataField(required: true)]
    public string Name = string.Empty;

    [DataField(required: true)]
    public EntProtoId Proto;

    [DataField]
    public int Capacity = 40;

    [DataField]
    public int RechargeAmount = 1;

    [DataField]
    public float RechargeCooldown = 5f;

    [DataField]
    public SoundSpecifier? RechargeSound;

    [DataField]
    public float FireRate = 6f;

    [DataField]
    public float ProjectileSpeed = 30f;

    [DataField]
    public SelectiveFire SelectedFireMode = SelectiveFire.FullAuto;

    [DataField]
    public SelectiveFire AvailableFireModes = SelectiveFire.FullAuto;

    [DataField]
    public SoundSpecifier? SoundGunshot;
}
