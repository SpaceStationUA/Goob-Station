// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Runtime.InteropServices;
using Content.Shared.NPC;
using Robust.Shared.Collections;
using Robust.Shared.Map.Components;
using Timer = System.Diagnostics.Stopwatch;

namespace Content.Server.NPC.Pathfinding;

public sealed partial class PathfindingSystem
{
    private readonly List<(PathfindingBreadcrumb[,] Points, int X, int Y)> _probeTiles = new();
    private bool _probeCapture;
    private int _probeMode;
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int ProbeNativeRect(ref PathfindingBreadcrumb first, ref Box2i output);
    private ProbeNativeRect _probeNative = default!;

    private static void ProbeLegacy(PathfindingBreadcrumb[,] points, int x, int y, ref ValueList<Box2i> tilePolys)
    {
        tilePolys.Clear();
        // Now we got tile data and we can get the polys
        var data = points[x * SubStep, y * SubStep].Data;
        var start = Vector2i.Zero;

        for (var i = 0; i < SubStep * SubStep; i++)
        {
            var ix = i / SubStep;
            var iy = i % SubStep;

            var nextX = (i + 1) / SubStep;
            var nextY = (i + 1) % SubStep;

            // End point
            if (iy == SubStep - 1 ||
                !points[x * SubStep + nextX, y * SubStep + nextY].Data.Equals(data))
            {
                tilePolys.Add(new Box2i(start, new Vector2i(ix, iy)));

                if (i < (SubStep * SubStep) - 1)
                {
                    start = new Vector2i(nextX, nextY);
                    data = points[x * SubStep + nextX, y * SubStep + nextY].Data;
                }
            }
        }

        // Now combine the lines
        var anyCombined = true;

        while (anyCombined)
        {
            anyCombined = false;

            for (var i = 0; i < tilePolys.Count; i++)
            {
                var poly = tilePolys[i];
                data = points[x * SubStep + poly.Left, y * SubStep + poly.Bottom].Data;

                for (var j = i + 1; j < tilePolys.Count; j++)
                {
                    var nextPoly = tilePolys[j];
                    var nextData = points[x * SubStep + nextPoly.Left, y * SubStep + nextPoly.Bottom].Data;

                    // Oh no, Combine
                    if (poly.Bottom == nextPoly.Bottom &&
                        poly.Top == nextPoly.Top &&
                        poly.Right + 1 == nextPoly.Left &&
                        data.Equals(nextData))
                    {
                        tilePolys.RemoveAt(j);
                        j--;
                        poly = new Box2i(poly.Left, poly.Bottom, poly.Right + 1, poly.Top);
                        anyCombined = true;
                    }
                }

                tilePolys[i] = poly;
            }
        }
    }

    private static int ProbeManaged(PathfindingBreadcrumb[,] points, int baseX, int baseY, Span<Box2i> boxes)
    {
        Span<int> last = stackalloc int[SubStep];
        last.Fill(-1);
        var count = 0;
        for (var x = 0; x < SubStep; x++)
        {
            for (var y = 0; y < SubStep;)
            {
                var data = points[baseX + x, baseY + y].Data;
                var top = y;
                while (top + 1 < SubStep && points[baseX + x, baseY + top + 1].Data.Equals(data))
                    top++;

                var i = last[y];
                if (i >= 0 && boxes[i].Right + 1 == x && boxes[i].Top == top &&
                    points[baseX + x - 1, baseY + y].Data.Equals(data))
                {
                    boxes[i].Right = x;
                }
                else
                {
                    last[y] = count;
                    boxes[count++] = new Box2i(x, y, x, top);
                }

                y = top + 1;
            }
        }
        return count;
    }

    private static bool ProbeUniform(PathfindingBreadcrumb[,] p, int bx, int by)
    {
        var d = p[bx, by].Data;
        for (var x = bx; x < bx + SubStep; x++)
        {
            if (!p[x, by].Data.Equals(d) || !p[x, by + 1].Data.Equals(d) ||
                !p[x, by + 2].Data.Equals(d) || !p[x, by + 3].Data.Equals(d))
                return false;
        }
        return true;
    }

    private int ProbeTile(int mode, PathfindingBreadcrumb[,] points, int x, int y, Span<Box2i> boxes)
    {
        if (mode >= 3 && ProbeUniform(points, x, y))
        {
            boxes[0] = new Box2i(0, 0, SubStep - 1, SubStep - 1);
            return 1;
        }

        return (mode & 1) == 1 ? ProbeManaged(points, x, y, boxes) : _probeNative(ref points[x, y], ref boxes[0]);
    }

    private void ProbeCheck(PathfindingBreadcrumb[,] p, int x, int y, ref ValueList<Box2i> legacy, Span<Box2i> boxes)
    {
        ProbeLegacy(p, x / SubStep, y / SubStep, ref legacy);
        for (var mode = 1; mode <= 4; mode++)
        {
            var n = ProbeTile(mode, p, x, y, boxes);
            if (n != legacy.Count || !legacy.Span.SequenceEqual(boxes[..n]))
                throw new InvalidOperationException($"Probe parity mode={mode} at {x},{y}: {n} vs {legacy.Count}");
        }
    }

    public void ProbeGrid(Entity<MapGridComponent> grid, GridPathfindingComponent comp)
    {
        var handle = NativeLibrary.Load(Environment.GetEnvironmentVariable("PATH_CORE_LIB")!);
        _probeNative = Marshal.GetDelegateForFunctionPointer<ProbeNativeRect>(NativeLibrary.GetExport(handle, "path_core_tile_rects"));
        if (Marshal.SizeOf<PathfindingBreadcrumb>() != 24 || Marshal.SizeOf<Box2i>() != 16)
            throw new InvalidOperationException("Bad layout");
        var chunks = comp.Chunks.Values.OrderBy(c => c.Origin.X).ThenBy(c => c.Origin.Y).ToArray();
        _probeCapture = true;
        foreach (var chunk in chunks)
            BuildBreadcrumbs(chunk, grid);
        _probeCapture = false;
        if (_probeTiles.Count < 100)
            throw new InvalidOperationException("No tiles");
        var legacy = new ValueList<Box2i>(SubStep);
        Span<Box2i> boxes = stackalloc Box2i[SubStep * SubStep];
        var uniform = 0;
        foreach (var (p, x, y) in _probeTiles)
        {
            ProbeCheck(p, x, y, ref legacy, boxes);
            if (legacy.Count == 1)
                uniform++;
        }
        var synthetic = new PathfindingBreadcrumb[32,32];
        var random = new Random(43);
        for (var k = 0; k < 100000; k++)
        {
            for (var j = 0; j < SubStep * SubStep; j++)
            {
                var flags = k < 65536 ? (k >> j) & 1 : random.Next(4);
                var v = k < 65536 ? 0 : random.Next(6);
                synthetic[j / SubStep, j % SubStep].Data = new PathfindingData((PathfindingBreadcrumbFlag) flags,
                    v & 1, v & 2, v switch { 4 => float.NaN, 5 => -0f, _ => v });
            }
            ProbeCheck(synthetic, 0, 0, ref legacy, boxes);
        }
        Console.WriteLine($"NavParity chunks={chunks.Length} samples={_probeTiles.Count} uniform={uniform} synthetic=100000");
        var modes = new[] {0, 1, 2, 3, 4};
        var process = System.Diagnostics.Process.GetCurrentProcess();
        for (var round = -2; round < 10; round++)
        {
            for (var i = 0; i < modes.Length; i++)
            {
                var mode = (i + round + 5) % 5;
                if ((round & 1) != 0)
                    mode = 4 - mode;
                _probeMode = mode;
                var sum = 0;
                var repeats = Math.Max(1, 250000 / _probeTiles.Count);
                var start = Timer.GetTimestamp();
                for (var lap = 0; lap < repeats; lap++)
                {
                    foreach (var (p, x, y) in _probeTiles)
                    {
                        if (mode == 0)
                        {
                            ProbeLegacy(p, x / SubStep, y / SubStep, ref legacy);
                            sum += legacy.Count;
                        }
                        else
                        {
                            sum += ProbeTile(mode, p, x, y, boxes);
                        }
                    }
                }
                var rectNs = Timer.GetElapsedTime(start).TotalNanoseconds / (_probeTiles.Count * repeats);
                var cpu = process.TotalProcessorTime;
                var alloc = GC.GetAllocatedBytesForCurrentThread();
                start = Timer.GetTimestamp();
                const int passes = 5;
                for (var lap = 0; lap < passes; lap++)
                {
                    foreach (var c in chunks)
                        BuildBreadcrumbs(c, grid);
                }
                var us = Timer.GetElapsedTime(start).TotalMicroseconds / (chunks.Length * passes);
                var bytes = (GC.GetAllocatedBytesForCurrentThread() - alloc) / (chunks.Length * passes);
                var cpuUs = (process.TotalProcessorTime - cpu).TotalMicroseconds / (chunks.Length * passes);
                Console.WriteLine($"NavProbe round={round} mode={mode} rectNs={rectNs:F3} us={us:F3} cpuUs={cpuUs:F3} bytes={bytes} checksum={sum}");
            }
        }
        _probeMode = 0;
    }
}
