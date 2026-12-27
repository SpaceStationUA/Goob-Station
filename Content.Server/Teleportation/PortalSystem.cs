// SPDX-License-Identifier: MIT

using Content.Server._Pirate.Towing; // Pirate
using Content.Server._Pirate.StationEvents.Events; // Pirate
using Content.Shared.Teleportation.Components; // Pirate
using Content.Shared.Administration.Logs;
using Content.Shared.Database;
using Content.Shared.Ghost;
using Content.Shared.Mind.Components;
using Content.Shared.Teleportation.Systems;
using Robust.Shared.Map;

namespace Content.Server.Teleportation;

public sealed class PortalSystem : SharedPortalSystem
{
    [Dependency] private readonly ISharedAdminLogManager _adminLogger = default!;

    // Pirate: use the normal portal effects and restrictions, but only allow safe exits.
    [Dependency] private readonly WormholeAnomalySystem _wormholes = default!;

    [Dependency] private readonly TowingSystem _towing = default!;

    protected override void DetachCarriedHooks(EntityUid subject) => _towing.UnlinkCarriedHooks(subject);

    protected override bool CanPlaceTow(EntityUid portal, EntityCoordinates landing)
        => HasComp<WormholeAnomalyComponent>(portal)
            ? _wormholes.IsSafeDestination(landing)
            : base.CanPlaceTow(portal, landing);

    protected override EntityCoordinates? GetRandomDestination(Entity<PortalComponent> ent)
        => HasComp<WormholeAnomalyComponent>(ent)
            ? _wormholes.FindDestination(Transform(ent), ent.Comp.MaxRandomRadius)
            : base.GetRandomDestination(ent);

    // TODO Move to shared
    protected override void LogTeleport(EntityUid portal, EntityUid subject, EntityCoordinates source,
        EntityCoordinates target)
    {
        if (HasComp<MindContainerComponent>(subject) && !HasComp<GhostComponent>(subject))
            _adminLogger.Add(LogType.Teleport, LogImpact.Low, $"{ToPrettyString(subject):player} teleported via {ToPrettyString(portal)} from {source} to {target}");
    }
}