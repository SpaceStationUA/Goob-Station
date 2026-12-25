// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.CrewChoice;

[Serializable, NetSerializable]
public sealed class CrewChoiceState(string title, string description, string[] choices, TimeSpan deadline) : EuiStateBase
{
    public readonly string Title = title;
    public readonly string Description = description;
    public readonly string[] Choices = choices;
    public readonly TimeSpan Deadline = deadline;
}

[Serializable, NetSerializable]
public sealed class SelectCrewChoice(int index) : EuiMessageBase
{
    public readonly int Index = index;
}
