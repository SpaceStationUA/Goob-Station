// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared;
using Robust.Shared.GameStates;
using Robust.Shared.Map.Enumerators;

namespace Content.Server.Parallax;

public sealed partial class BiomeSystem
{
    // One new row when walking at the default range costs nine chunks. Load it as
    // usual and reserve the visibility check for larger bursts such as FTL arrival.
    private const int PrefetchLimit = 9;
    private const int PvsChunkSize = ChunkEntitySystem.ChunkSize;
    private readonly HashSet<Vector2i> _visibleBiomeRegions = new();

    private HashSet<Vector2i>? GetVisibleBiomeRegions(EntityUid map)
    {
        if (!_configManager.GetCVar(CVars.NetPVS))
            return null;

        // Match PvsSystem.CalcViewBounds, including entire PVS chunks touching the
        // priority range. Biome chunks are smaller and aligned to the same origin.
        var size = MathF.Max(PvsChunkSize, MathF.Max(_configManager.GetCVar(CVars.NetMaxUpdateRange),
            _configManager.GetCVar(CVars.NetPvsPriorityRange)));
        _visibleBiomeRegions.Clear();
        foreach (var uid in _handledEntities)
        {
            if (!_xformQuery.TryGetComponent(uid, out var xform) || xform.MapUid != map)
                continue;

            // Cover both the body and an offset or zoomed-out camera conservatively.
            var radius = size / 2f;
            if (TryComp<EyeComponent>(uid, out var eye))
            {
                radius *= MathF.Max(1f, eye.PvsScale);
                radius += MathF.Max(MathF.Abs(eye.Offset.X), MathF.Abs(eye.Offset.Y));
            }

            if (radius >= _loadRange)
                return null;

            var chunks = new ChunkIndicesEnumerator(_transform.GetWorldPosition(xform), radius, PvsChunkSize);
            while (chunks.MoveNext(out var index))
                _visibleBiomeRegions.Add(index.Value);
        }

        return _visibleBiomeRegions;
    }
}
