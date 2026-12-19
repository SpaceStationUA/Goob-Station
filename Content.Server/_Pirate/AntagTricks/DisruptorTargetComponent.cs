// SPDX-License-Identifier: AGPL-3.0-or-later
namespace Content.Server._Pirate.AntagTricks;

/// <summary>Keep a queued disruptor incident on the station where it was paid for, even if the operator leaves.</summary>
[RegisterComponent]
public sealed partial class DisruptorTargetComponent : Component
{
    public EntityUid Station;
}
