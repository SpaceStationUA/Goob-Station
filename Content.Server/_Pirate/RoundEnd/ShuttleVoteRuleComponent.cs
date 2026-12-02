// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.RoundEnd;

[RegisterComponent]
public sealed partial class ShuttleVoteRuleComponent : Component
{
    [DataField]
    public string? FirstVoteCVar;

    [DataField]
    public TimeSpan? FirstVote;

    [DataField]
    public string? RepeatVoteCVar;

    [DataField]
    public TimeSpan? RepeatVote;
}
