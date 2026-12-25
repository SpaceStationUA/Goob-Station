// SPDX-License-Identifier: MIT
// Peaceful event variant of ProjectOmu/OmuStation #2232.

namespace Content.Server._Pirate.Crewlet;

[RegisterComponent, Access(typeof(CrewletSystem))]
public sealed partial class CrewletOwnerComponent : Component
{
    public EntityUid Companion;
    public EntityUid? LastBall;
    public TimeSpan BallExpires;
}

[RegisterComponent, Access(typeof(CrewletSystem))]
public sealed partial class CrewletComponent : Component
{
    public EntityUid Host;
    public EntityUid? Fetch;
    public TimeSpan FetchExpires;
    public TimeSpan? RetryDropAt;
    public TimeSpan StayUntil;
    public TimeSpan RetryPathAt;
    public TimeSpan NextCommand;
    public TimeSpan NextReaction;
    public TimeSpan NextMusicCheck;
    public TimeSpan NextDanceBeat;
    public int DanceBeats;
    public bool Hug;
    public TimeSpan? MeltAt;
}
