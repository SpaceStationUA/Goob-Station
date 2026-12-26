// SPDX-FileCopyrightText: 2023-2026 RMC-14
// SPDX-License-Identifier: MIT

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Pushup;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class RMCPushupComponent : Component
{
    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(1.2);

    [DataField]
    public float ProperOffsetPixels = 5f;

    [DataField]
    public float KneeOffsetPixels = 2.5f;

    [DataField]
    public float MinimumStaminaFraction = 0.1f;

    [DataField]
    public float BaseStaminaCost = 2.5f;

    [DataField]
    public float MinimumStaminaCost = 1;

    [DataField]
    public float GearClassModifier = 0.5f;

    [DataField]
    public float StarvingModifier = 2;

    [DataField]
    public float InjuredModifier = 2;

    [DataField]
    public float InjuredThreshold = 0.1f;

    [DataField]
    public float KneeModifier = -2;

    [DataField, AutoNetworkedField]
    public bool Active;

    [DataField, AutoNetworkedField]
    public RMCPushupForm Form;

    [DataField, AutoNetworkedField]
    public bool Routine;

    public ushort? CurrentDoAfter;

    public int Count;
}

public enum RMCPushupForm : byte
{
    Proper,
    Knees,
}
