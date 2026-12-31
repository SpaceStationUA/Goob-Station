# SPDX-License-Identifier: MIT
# RunnerProbe.Marks totals per block. Both durations are wall time in Stopwatch ticks.
# 120 data_ticks      UpdateOverlayData, including Dirty and InvalidTiles.Clear
# 121 session_ticks   UpdateSessions, including the parallel barrier, excluding probe reduction
# 122 data_calls      overlay data passes
# 123 session_calls   session passes
# 124 accepted        invalidation added to the current set
# 125 duplicate       invalidation already in the current set
# 126 checked         unique invalidated tiles processed, possibly queued last block
# 127 changed         tiles for which UpdateChunkTile returned true
# 128 initialized     populated tiles with no prior visual data
# 129 missing         processed coordinates no longer present in gridAtmosphere.Tiles
# 130 removed_tiles   missing coordinates with prior data reset to default
# 131 thermal_fire    existing tile changed thermal byte/fire, possibly opacity too
#                     opacity-only changes = 127 - 128 - 130 - 131
# 132 changed_chunks  distinct chunks changed per data pass, summed across passes
# 133 new_chunks      cache entries created
# 134 cached_chunks   sum of post-pass cache sizes, divide by 122 for mean total
# 135 grids           grid visits in data passes
# 136 pending_grids   grid visits with at least one invalidated tile
# 137 sessions        player jobs completed
# 138 range_checks    chunk lookups on visible grids with overlays
# 139 old_checks      membership checks to find chunks leaving a retained grid
# 140 range_hits      lookups that found a stored overlay chunk
# 141 fresh           updated entries newer than LastSessionUpdate, including new viewers
# 142 entering        older entries sent because the viewer entered range
# 143 removed_chunks  removal entries, including whole grids leaving range
# 144 events          player events raised, before dummy channel transport drops
from pathlib import Path

path = Path("Content.Server/Atmos/EntitySystems/GasTileOverlaySystem.cs")
source = path.read_text()


def replace_once(old, new):
    global source
    assert source.count(old) == 1, old
    source = source.replace(old, new, 1)


# Invalidation is part of the atmosphere work. Distinguish it from consumption
# without adding another hash lookup or a timer to the tile path.
replace_once(
    "                grid.Comp.InvalidTiles.Add(index);",
    """            {
                if (grid.Comp.InvalidTiles.Add(index))
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[124] += 1;
                else
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[125] += 1;
            }""",
)
replace_once(
    """                if (oldData.Equals(default))
                    return false;

                chunk.LastUpdate = _gameTiming.CurTick;""",
    """                global::Robust.Shared.GameObjects.RunnerProbe.Marks[129] += 1;
                if (oldData.Equals(default))
                    return false;

                global::Robust.Shared.GameObjects.RunnerProbe.Marks[130] += 1;
                chunk.LastUpdate = _gameTiming.CurTick;""",
)
replace_once(
    "                oldData = new GasOverlayData(tile.Hotspot.State, new byte[VisibleGasId.Length], newByteTemp);",
    """                global::Robust.Shared.GameObjects.RunnerProbe.Marks[128] += 1;
                oldData = new GasOverlayData(tile.Hotspot.State, new byte[VisibleGasId.Length], newByteTemp);""",
)
replace_once(
    "                oldData = new GasOverlayData(tile.Hotspot.State, oldData.Opacity, newByteTemp);",
    """                global::Robust.Shared.GameObjects.RunnerProbe.Marks[131] += 1;
                oldData = new GasOverlayData(tile.Hotspot.State, oldData.Opacity, newByteTemp);""",
)
replace_once(
    "            var query = AllEntityQuery<GasTileOverlayComponent, GridAtmosphereComponent, MetaDataComponent>();",
    """            var gasProbeTick = _gameTiming.CurTick;
            var query = AllEntityQuery<GasTileOverlayComponent, GridAtmosphereComponent, MetaDataComponent>();""",
)
replace_once(
    "                foreach (var index in overlay.InvalidTiles)",
    """                var gasProbeBefore = overlay.Chunks.Count;
                var gasProbePending = overlay.InvalidTiles.Count;
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[126] += gasProbePending;
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[135] += 1;
                if (gasProbePending != 0)
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[136] += 1;
                foreach (var index in overlay.InvalidTiles)""",
)
replace_once(
    "                    changed |= UpdateChunkTile(gam, chunk, index);",
    """                    var previousUpdate = chunk.LastUpdate;
                    if (UpdateChunkTile(gam, chunk, index))
                    {
                        changed = true;
                        global::Robust.Shared.GameObjects.RunnerProbe.Marks[127] += 1;
                        if (previousUpdate != gasProbeTick)
                            global::Robust.Shared.GameObjects.RunnerProbe.Marks[132] += 1;
                    }""",
)
replace_once(
    "                overlay.InvalidTiles.Clear();",
    """                global::Robust.Shared.GameObjects.RunnerProbe.Marks[133] += overlay.Chunks.Count - gasProbeBefore;
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[134] += overlay.Chunks.Count;
                overlay.InvalidTiles.Clear();""",
)
replace_once(
    "            UpdateOverlayData();",
    """            var gasDataStart = global::System.Diagnostics.Stopwatch.GetTimestamp();
            UpdateOverlayData();
            global::Robust.Shared.GameObjects.RunnerProbe.Marks[120] += global::System.Diagnostics.Stopwatch.GetTimestamp() - gasDataStart;
            global::Robust.Shared.GameObjects.RunnerProbe.Marks[122] += 1;""",
)

# One struct write per player. The main thread sums only the slots used by the
# current pass, after ProcessNow joins all workers. No shared increments in jobs.
replace_once(
    "        private UpdatePlayerJob _updateJob;",
    """        private UpdatePlayerJob _updateJob;
        private struct GasProbeSession
        {
            public int RangeChecks, OldChecks, RangeHits, Fresh, Entering, Removed, Events;
        }

        private GasProbeSession[] _gasProbeSessions = Array.Empty<GasProbeSession>();""",
)
replace_once(
    "            _parMan.ProcessNow(_updateJob, _sessions.Count);",
    """            if (_gasProbeSessions.Length < _sessions.Count)
                _gasProbeSessions = new GasProbeSession[_sessions.Count];
            _parMan.ProcessNow(_updateJob, _sessions.Count);""",
)
replace_once(
    "                var playerSession = Sessions[index];",
    """                var gasProbe = default(GasProbeSession);
                var playerSession = Sessions[index];""",
)
replace_once(
    "                    foreach (var chunk in oldIndices)",
    """                    gasProbe.OldChecks += oldIndices.Count;
                    foreach (var chunk in oldIndices)""",
)
replace_once(
    "                    foreach (var gIndex in gridChunks)",
    """                    gasProbe.RangeChecks += gridChunks.Count;
                    foreach (var gIndex in gridChunks)""",
)
replace_once(
    """                        if (value.LastUpdate > LastSessionUpdate || previousChunks == null || !previousChunks.Contains(gIndex))
                            (dataToSend ??= new()).Add(value);""",
    """                        gasProbe.RangeHits++;
                        var gasFresh = value.LastUpdate > LastSessionUpdate;
                        if (gasFresh || previousChunks == null || !previousChunks.Contains(gIndex))
                        {
                            if (gasFresh)
                                gasProbe.Fresh++;
                            else
                                gasProbe.Entering++;
                            (dataToSend ??= new()).Add(value);
                        }""",
)
replace_once(
    """                if (ev != null)
                    System.RaiseNetworkEvent(ev, playerSession.Channel);""",
    """                if (ev != null)
                {
                    foreach (var removed in ev.RemovedChunks.Values)
                        gasProbe.Removed += removed.Count;
                    System.RaiseNetworkEvent(ev, playerSession.Channel);
                    gasProbe.Events = 1;
                }
                System._gasProbeSessions[index] = gasProbe;""",
)
replace_once(
    """                UpdateSessions();
                return;""",
    """                var gasSessionStart = global::System.Diagnostics.Stopwatch.GetTimestamp();
                UpdateSessions();
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[121] += global::System.Diagnostics.Stopwatch.GetTimestamp() - gasSessionStart;
                global::Robust.Shared.GameObjects.RunnerProbe.Marks[123] += 1;
                if (!PvsEnabled)
                    return;

                global::Robust.Shared.GameObjects.RunnerProbe.Marks[137] += _sessions.Count;
                for (var i = 0; i < _sessions.Count; i++)
                {
                    ref readonly var sample = ref _gasProbeSessions[i];
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[138] += sample.RangeChecks;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[139] += sample.OldChecks;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[140] += sample.RangeHits;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[141] += sample.Fresh;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[142] += sample.Entering;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[143] += sample.Removed;
                    global::Robust.Shared.GameObjects.RunnerProbe.Marks[144] += sample.Events;
                }
                return;""",
)

for index in range(120, 145):
    assert source.count(f"global::Robust.Shared.GameObjects.RunnerProbe.Marks[{index}] +=") == 1, index
path.write_text(source)
