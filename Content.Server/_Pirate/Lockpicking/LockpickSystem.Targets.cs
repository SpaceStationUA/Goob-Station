// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Shuttles.Components;
using Content.Shared.Access;
using Content.Shared.Access.Systems;
using Content.Shared.Doors.Components;
using Content.Shared.Doors.Systems;
using Content.Shared.Tag;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Lockpicking;

public sealed partial class LockpickSystem
{
    [Dependency] private readonly AccessReaderSystem _access = default!;
    [Dependency] private readonly SharedDoorSystem _doors = default!;
    [Dependency] private readonly TagSystem _tags = default!;

    private static readonly ProtoId<TagPrototype> HighSecDoor = "HighSecDoor";

    // Only station access levels are eligible. Special access such as Armory or CentralCommand stays protected.
    private static readonly HashSet<ProtoId<AccessLevelPrototype>> BasicAccess =
    [
        "Maintenance", "Service", "Bar", "Kitchen", "Hydroponics", "Janitor", "Theatre", "Chapel", "Lawyer",
        "Cargo", "Salvage", "Engineering", "Atmospherics", "Research", "Robotics", "Genetics", "Journalism",
        "Medical", "Chemistry", "Paramedic",
    ];

    private static readonly HashSet<ProtoId<AccessLevelPrototype>> ElectronicAccess =
    [
        "Command", "Captain", "HeadOfPersonnel", "HeadOfSecurity", "ChiefEngineer", "ChiefMedicalOfficer",
        "ResearchDirector", "Quartermaster", "Security", "Detective", "Brig", "BlueshieldOfficer",
        "NanotrasenRepresentative", "Mantis",
    ];

    // Null means there is no locked target. Tier None is a lock that rejects both picks.
    private LockpickChallenge? GetChallenge(EntityUid target, EntityUid user, LockpickComponent pick)
    {
        if (HasComp<DoorComponent>(target))
            return GetDoorChallenge(target, user);

        if (!_lock.IsLocked(target))
            return null;

        if (!TryComp<LockpickableComponent>(target, out var storage))
            return new LockpickChallenge();

        var rounds = storage.Rounds ?? (storage.Tier == LockpickTier.Electronic ? 3 : 1);
        return new LockpickChallenge(storage.Tier, rounds, 4, storage.TimeLimit ?? pick.TimeLimit);
    }

    private bool IsClosedAirlock(EntityUid target)
    {
        return TryComp<DoorComponent>(target, out var door) && door.ClickOpen &&
               door.State is DoorState.Closed or DoorState.Denying &&
               TryComp<AirlockComponent>(target, out var airlock) && airlock.Powered &&
               !airlock.EmergencyAccess && !_doors.IsBolted(target);
    }

    private LockpickChallenge? GetDoorChallenge(EntityUid target, EntityUid user)
    {
        if (!IsClosedAirlock(target) || _doors.HasAccess(target, user))
            return null;

        if (HasComp<DockingComponent>(target) || HasComp<FirelockComponent>(target) ||
            _tags.HasTag(target, HighSecDoor) || !_access.GetMainAccessReader(target, out var reader) ||
            reader.Value.Comp.AccessLists.Count == 0)
            return new LockpickChallenge();

        // Read the installed board, including map overrides. The most restrictive tag wins.
        var tier = LockpickTier.Basic;
        var captain = false;
        foreach (var group in reader.Value.Comp.AccessLists)
        {
            if (group.Count == 0)
                return null;

            foreach (var access in group)
            {
                if (BasicAccess.Contains(access))
                    continue;

                if (!ElectronicAccess.Contains(access))
                    return new LockpickChallenge();

                tier = LockpickTier.Electronic;
                captain |= access.Id == "Captain";
            }
        }

        if (captain)
            return new LockpickChallenge(tier, 6, 6, TimeSpan.FromSeconds(60), Door: true);

        return tier == LockpickTier.Electronic
            ? new LockpickChallenge(tier, 5, 6, TimeSpan.FromSeconds(40), Door: true)
            : new LockpickChallenge(tier, 3, 6, TimeSpan.FromSeconds(20), Door: true);
    }
}
