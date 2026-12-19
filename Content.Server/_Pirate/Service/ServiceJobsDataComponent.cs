// SPDX-License-Identifier: AGPL-3.0-only
// Ported from Impstation #3377.

namespace Content.Server._Pirate.Service;

[RegisterComponent, Access(typeof(ServiceJobBoardSystem))]
public sealed partial class ServiceJobsDataComponent : Component
{
    public readonly ServiceEventSchedule Schedule = new();
}

/// <summary>
/// Each station owns a single schedule shared by all its service consoles.
/// A second selection of the same event cancels its broadcast.
/// </summary>
public sealed class ServiceEventSchedule
{
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(5);

    public int Revision { get; private set; }
    public string? ActiveJob { get; private set; }
    public TimeSpan? EndTime { get; private set; }

    public bool Select(int revision, string job, TimeSpan now, TimeSpan preparation)
    {
        if (revision != Revision)
            return false;

        if (EndTime == null)
        {
            ActiveJob = job;
            EndTime = now + preparation;
        }
        else if (ActiveJob == job && now < EndTime)
        {
            ActiveJob = null;
            EndTime = now + Cooldown;
        }
        else
        {
            return false;
        }

        Revision++;
        return true;
    }

    public bool Advance(TimeSpan now, out string? announce)
    {
        announce = null;
        if (EndTime is not { } end || now < end)
            return false;

        announce = ActiveJob;
        ActiveJob = null;
        EndTime = announce == null ? null : now + Cooldown;
        Revision++;
        return true;
    }
}
