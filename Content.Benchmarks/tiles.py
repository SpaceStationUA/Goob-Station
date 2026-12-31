# SPDX-License-Identifier: AGPL-3.0-or-later
from pathlib import Path
p=Path('Content.Server/Atmos/EntitySystems/GasTileOverlaySystem.cs')
s=p.read_text().replace('using System.Linq;', '''using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using Stopwatch = System.Diagnostics.Stopwatch;''')
s=s.replace('                grid.Comp.InvalidTiles.Add(index);','''            {
                grid.Comp.InvalidTiles.Add(index);
                _tileBench.GetOrCreateValue(grid.Comp).Input.Add(index);
            }''')
i=s.index('        private bool UpdateChunkTile(')
j=s.index('        private void UpdateOverlayData()')
variant=s[i:j].replace('private bool UpdateChunkTile(', 'private bool FastTile(ReadOnlySpan<Vector256<float>> levels, ')
marker='            if (tile is {Air: not null, NoGridTile: false})'
assert variant.count(marker)==1
variant=variant.replace(marker,'''            if (!changed && !levels.IsEmpty && tile is {Air: not null, NoGridTile: false} &&
                AtmosphereSystem.GetMolesForOverlay(tile.Air).Length == 16 && oldData.Opacity.Length == VisibleGasId.Length)
            {
                var air = MemoryMarshal.Cast<float, Vector256<float>>(AtmosphereSystem.GetMolesForOverlay(tile.Air));
                if (Vector256.LessThanAll(air[0], levels[0]) && Vector256.LessThanAll(air[1], levels[1])
                    && !oldData.Opacity.AsSpan().ContainsAnyExcept((byte)0))
                {
                    _saved++;
                    return false;
                }
            }

'''+marker)
s=s[:j]+variant+'''
        private sealed class OverlayProbe
        {
            public readonly List<Vector2i> Input = new();
            public readonly OverlayRun[] Systems = {new(), new(), new(), new()};
        }

        private sealed class OverlayRun
        {
            public readonly HashSet<Vector2i> Tiles = new();
            public readonly Dictionary<Vector2i, ulong> Masks = new();
            public readonly Dictionary<Vector2i, GasOverlayChunk> Chunks = new();
        }

        private readonly ConditionalWeakTable<GasTileOverlayComponent, OverlayProbe> _tileBench = new();
        private int _testOrder;
        private int _saved;

        private bool RunOverlay(int mode, OverlayProbe probe, GridAtmosphereComponent gam, long[] counters)
        {
            var idx = mode * 10;
            var group = (mode & 1) != 0;
            var simd = (mode & 2) != 0;
            var data = probe.Systems[mode];
            _saved = 0;
            var start = Stopwatch.GetTimestamp();
            if (group)
            {
                foreach (var tile in probe.Input)
                {
                    var key = new Vector2i(tile.X >> 3, tile.Y >> 3);
                    ref var mask = ref CollectionsMarshal.GetValueRefOrAddDefault(data.Masks, key, out _);
                    mask |= 1UL << ((tile.X & 7) + ((tile.Y & 7) << 3));
                }
            }
            else
            {
                foreach (var tile in probe.Input)
                    data.Tiles.Add(tile);
            }
            var mid = Stopwatch.GetTimestamp();
            Span<float> values = stackalloc float[16];
            if (simd)
            {
                values.Fill(float.PositiveInfinity);
                foreach (var gasId in VisibleGasId)
                    values[gasId] = _atmosphereSystem.GetGas(gasId).GasMolesVisible;
            }
            var levels = MemoryMarshal.Cast<float, Vector256<float>>(values);
            var changed = false;
            var count = 0;
            var masks = data.Masks.Count;
            if (group)
            {
                foreach (var (key, mask) in data.Masks)
                {
                    if (!data.Chunks.TryGetValue(key, out var chunk))
                        data.Chunks[key] = chunk = new GasOverlayChunk(key);
                    for (var bits = mask; bits != 0; bits &= bits - 1)
                    {
                        var bit = BitOperations.TrailingZeroCount(bits);
                        var index = chunk.Origin + new Vector2i(bit & 7, bit >> 3);
                        changed |= simd ? FastTile(levels, gam, chunk, index) : UpdateChunkTile(gam, chunk, index);
                        count++;
                    }
                }
                data.Masks.Clear();
            }
            else
            {
                foreach (var index in data.Tiles)
                {
                    var key = GetGasChunkIndices(index);
                    if (!data.Chunks.TryGetValue(key, out var chunk))
                        data.Chunks[key] = chunk = new GasOverlayChunk(key);
                    changed |= simd ? FastTile(levels, gam, chunk, index) : UpdateChunkTile(gam, chunk, index);
                    count++;
                }
                data.Tiles.Clear();
            }
            var end = Stopwatch.GetTimestamp();
            counters[idx] += mid - start;
            counters[idx+1] += end - mid;
            counters[idx+2] += probe.Input.Count;
            counters[idx+3] += count;
            counters[idx+4] += masks;
            counters[idx+5] += _saved;
            counters[idx+6]++;
            counters[idx+7] += changed ? 1 : 0;
            return changed;
        }

        private void CheckOverlay(GasTileOverlayComponent overlay, GridAtmosphereComponent gam, bool changed)
        {
            if (overlay.InvalidTiles.Count == 0)
                return;
            var probe = _tileBench.GetOrCreateValue(overlay);
            var marks = global::Robust.Shared.GameObjects.RunnerProbe.Marks;
            var step = (_testOrder++ & 3) * 4;
            for (var i = 0; i < 4; i++)
            {
                var mode = "0132120323103021"[step+i] - '0';
                if (RunOverlay(mode, probe, gam, marks) != changed)
                    throw new InvalidOperationException("Different dirty result");
            }
            foreach (var variant in probe.Systems)
            {
                if (variant.Chunks.Count != overlay.Chunks.Count)
                    throw new InvalidOperationException("Different number of chunks");
                foreach (var index in overlay.InvalidTiles)
                {
                    var key = GetGasChunkIndices(index);
                    var expected = overlay.Chunks[key];
                    var actual = variant.Chunks[key];
                    var tile = expected.GetDataIndex(index);
                    if (expected.LastUpdate != actual.LastUpdate || !expected.TileData[tile].Equals(actual.TileData[tile]))
                        throw new InvalidOperationException($"Gas overlay changed at {index}");
                }
            }
            probe.Input.Clear();
        }

'''+s[j:]
marker='                overlay.InvalidTiles.Clear();'
assert s.count(marker)==1
s=s.replace(marker,'                CheckOverlay(overlay, gam, changed);\n'+marker)
p.write_text(s)
p=Path('Content.Server/Atmos/EntitySystems/AtmosphereSystem.Native.cs')
s=p.read_text()
marker="    internal static bool ValidGasOutput("
assert s.count(marker)==1
p.write_text(s.replace(marker,"    internal static ReadOnlySpan<float> GetMolesForOverlay(GasMixture mixture) => mixture.Moles;\n\n"+marker))
