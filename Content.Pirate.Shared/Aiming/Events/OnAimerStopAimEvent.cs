using Robust.Shared.GameObjects;

namespace Content.Pirate.Shared.Aiming.Events;

/// <summary>
/// Raised on a target when an aimer stops aiming at it without shooting.
/// </summary>
public sealed class OnAimerStopAimEvent : EntityEventArgs
{
    public readonly EntityUid Gun;
    public readonly EntityUid User;

    public OnAimerStopAimEvent(EntityUid gun, EntityUid user)
    {
        Gun = gun;
        User = user;
    }
}
