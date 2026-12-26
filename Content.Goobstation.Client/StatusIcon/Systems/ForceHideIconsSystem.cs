using Content.Goobstation.Shared.StatusIcon.Components;

namespace Content.Goobstation.Client.StatusIcon.Systems;

/// <summary>
/// Status icon hiding for <see cref="ForceHideIconsComponent"/> is handled in
/// <see cref="Content.Client.StatusIcon.StatusIconSystem"/> so the subscription does not
/// force ordered-event dispatch allocations on every status icon query.
/// </summary>
public sealed partial class ForceHideIconsSystem : EntitySystem
{
}
