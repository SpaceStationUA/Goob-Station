// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Screens;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StatusDisplayComponent : Component
{
    [DataField] public bool Arrivals;
    [AutoNetworkedField] public string AlertLevel = "green";
    [AutoNetworkedField] public DisplaySettings Settings = new();
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class StatusDisplayControllerComponent : Component
{
    [AutoNetworkedField] public DisplaySettings Settings = new();
}

[Serializable, NetSerializable]
public enum StatusDisplayContent : byte
{
    Text,
    CurrentTime,
    EstimatedTimeOfArrival,
    AlertLevel,
}

[Serializable, NetSerializable]
public sealed record DisplaySettings(
    StatusDisplayContent Content = StatusDisplayContent.CurrentTime,
    bool ShowAlertBorder = false,
    string Line1 = "",
    string Line2 = "")
{
    public const int LineLimit = 64;

    public bool Valid()
    {
        return Enum.IsDefined(Content) && ValidLine(Line1) && ValidLine(Line2);
    }

    private static bool ValidLine(string text)
        => text is { Length: <= LineLimit } && !text.Any(char.IsControl);

    public StatusDisplayContent GetContent(TimeSpan now, TimeSpan targetTime)
        => targetTime > now ? StatusDisplayContent.EstimatedTimeOfArrival : Content;
}

[Serializable, NetSerializable]
public sealed class StatusDisplayConfigurationMessage(DisplaySettings settings) : BoundUserInterfaceMessage
{
    public readonly DisplaySettings Settings = settings;
}

[Serializable, NetSerializable]
public enum StatusDisplayLayers : byte
{
    Line1,
    Line2,
}
