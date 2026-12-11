// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.ParadoxClone;

[Serializable, NetSerializable]
public sealed class ParadoxCloneChoiceState(string[]? names, int revision) : EuiStateBase
{
    public readonly string[]? Names = names;
    public readonly int Revision = revision;
}

[Serializable, NetSerializable]
public sealed class ChooseParadoxSide(bool hostile) : EuiMessageBase
{
    public readonly bool Hostile = hostile;
}

[Serializable, NetSerializable]
public sealed class ChooseParadoxOriginal(int index, int revision) : EuiMessageBase
{
    public readonly int Index = index;
    public readonly int Revision = revision;
}
