// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class LegionCorruptedComponent : Component
{
    [DataField, AutoNetworkedField]
    public LegionHallucinationMode Mode = LegionHallucinationMode.Self;

    [DataField, AutoNetworkedField]
    public float Range = 24f;

    [DataField, AutoNetworkedField]
    public List<EntityUid> Replaced = new();

    [DataField]
    public float Fraction = 0.4f;

    [DataField]
    public int MinReplaced = 1;

    public int ReplaceTarget;

    public TimeSpan EndTime;

    public TimeSpan SleepRequired;

    public TimeSpan SleepProgress;

    public TimeSpan NextPick;
}
