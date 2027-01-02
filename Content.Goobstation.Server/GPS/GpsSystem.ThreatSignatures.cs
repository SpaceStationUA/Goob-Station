// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;

namespace Content.Goobstation.Server.GPS;

public sealed partial class GpsSystem
{
    [Dependency] private MobStateSystem _mobState = default!;

    private bool IsThreatInRange(GpsEntry entry, Vector2 gpsPosition)
    {
        if (!TryComp<GpsThreatSignatureComponent>(GetEntity(entry.NetEntity), out var signature))
            return true;

        return (entry.Coordinates.Position - gpsPosition).Length() <= signature.ShowRange;
    }

    private void AddThreatSignatureEntries(List<GpsEntry> entries)
    {
        var query = EntityQueryEnumerator<GpsThreatSignatureComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var signature, out var xform))
        {
            if (HasComp<MobStateComponent>(uid) && _mobState.IsDead(uid))
                continue;

            entries.Add(new GpsEntry(
                GetNetEntity(uid),
                Loc.GetString(signature.Label),
                signature.Icon,
                false,
                signature.Color,
                _transform.GetMapCoordinates(uid, xform)));
        }
    }
}
