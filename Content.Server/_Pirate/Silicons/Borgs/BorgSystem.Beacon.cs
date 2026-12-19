// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Medical;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Mind;
using Robust.Shared.Map;

namespace Content.Server.Silicons.Borgs;

public sealed partial class BorgSystem
{
    [Dependency] private readonly SharedTransformSystem _beaconTransform = default!;
    [Dependency] private readonly SharedMindSystem _beaconMind = default!;

    // Starlight #5728. Pirate's maintenance panel lock does not immobilize a borg.
    public BorgBeacon? GetEmergencyBeacon(EntityUid uid, float charge, bool hasBrain)
    {
        var transform = Transform(uid);
        if (transform.MapID == MapId.Nullspace)
            return null;

        var inactive = !hasBrain || !_beaconMind.TryGetMind(uid, out _, out _);
        if (!inactive && charge > 0f && _powerCell.HasDrawCharge(uid) && !_mobState.IsIncapacitated(uid))
            return null;

        var tile = _beaconTransform.GetGridOrMapTilePosition(uid, transform);
        int? deck = null;
        if (TryComp<CEZLinkedGridComponent>(transform.GridUid, out var linked))
        {
            // Match the elevator's one-based numbering, including basements and skipped depths.
            var floor = 1;
            foreach (var depth in linked.PeerGrids.Keys)
            {
                if (depth < linked.Depth)
                    floor++;
            }
            deck = floor;
        }

        return new BorgBeacon(tile.X, tile.Y, deck, inactive);
    }
}
