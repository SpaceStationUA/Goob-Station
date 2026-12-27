// SPDX-FileCopyrightText: 2025 Moffstation
// SPDX-License-Identifier: MIT

using Content.Shared.DoAfter;
using Content.Shared.Silicons.Laws;
using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Silicons.LawProgrammer;

[RegisterComponent, NetworkedComponent]
public sealed partial class LawProgrammerComponent : Component
{
    [DataField]
    public TimeSpan BaseAttemptDuration = TimeSpan.FromSeconds(1.5f);

    [DataField]
    public SoundSpecifier? AttemptSound;

    [DataField]
    public SoundSpecifier? SuccessSound;

    [DataField]
    public SoundSpecifier? FailureSound;

    [DataField]
    public string LawBoardSlot = "law_board_slot";
}

[RegisterComponent]
public sealed partial class LawProgrammerTargetComponent : Component
{
    [DataField]
    public bool IsImmune;

    [DataField]
    public float DurationMultiplier = 1f;
}

[Serializable, NetSerializable]
public sealed partial class ProgramLawsDoAfter : SimpleDoAfterEvent
{
    // Pirate: validate the same hardware and occupant without networking the mind or the laws.
    [NonSerialized] public EntityUid Board;
    [NonSerialized] public EntityUid Mind;
    [NonSerialized] public EntityUid? Brain;
    [NonSerialized] public SiliconLawset Laws = default!;
}

[Serializable, NetSerializable]
public enum LawReprogrammerVisuals : byte
{
    Filled,
}

[Serializable, NetSerializable]
public enum LawProgrammerUiKey : byte
{
    Key,
}

[Serializable, NetSerializable]
public sealed class LawProgrammerBuiState(string? name, List<SiliconLaw>? laws) : BoundUserInterfaceState
{
    public readonly string? Name = name;
    public readonly List<SiliconLaw>? Laws = laws;
}
