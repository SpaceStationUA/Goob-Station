namespace Content.Shared._DV.Psionics.Events;

/// <summary>
///     Raised after <see cref="Content.Shared._DV.Psionics.Components.MindBrokenComponent"/>
///     is shut down and its side effects were undone.
/// </summary>
[ByRefEvent]
public record struct MindBrokenRemovedEvent();
