using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Numerics;
using System.Runtime.InteropServices;

partial class Trial
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int PushNative(ref SeparationPoint first, uint count, uint mode);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int Trap();
    private static PushNative Native;
    private static Trap Error;

    private static void Grid(Span<SeparationPoint> p)
    {
        foreach (ref var a in p)
        {
            if (!(a.Radius >= 0f && a.Radius <= 1f) || !float.IsFinite(a.Position.X) || !float.IsFinite(a.Position.Y))
            {
                CalculateSeparation(p);
                return;
            }
        }
        Span<ulong> xs = stackalloc ulong[32];
        Span<ulong> ys = stackalloc ulong[32];
        static int Bin(float x) => (int)MathF.Floor(x * .5f) & 31;
        for (var start = 0; start < p.Length; start += 64)
        {
            var end = Math.Min(start+64, p.Length);
            xs.Clear();
            ys.Clear();
            for (var j = start; j < end; j++)
            {
                var x = Bin(p[j].Position.X);
                var y = Bin(p[j].Position.Y);
                var bit = 1UL << (j-start);
                xs[x] |= bit;
                xs[(x+1)&31] |= bit;
                xs[(x-1)&31] |= bit;
                ys[y] |= bit;
                ys[(y+1)&31] |= bit;
                ys[(y-1)&31] |= bit;
            }
            for (var i = 0; i + 1 < end; i++)
            {
                ref var first = ref p[i];
                var candidates = xs[Bin(first.Position.X)] & ys[Bin(first.Position.Y)];
                if (i >= start)
                    candidates &= ulong.MaxValue << (i + 1 - start);
                while (candidates != 0)
                {
                    var j = start + BitOperations.TrailingZeroCount(candidates);
                    candidates &= candidates-1;
                    ref var second = ref p[j];
                    var offset = first.Position - second.Position;
                    var spacing = (first.Radius + second.Radius) * 0.9f;
                    var distanceSquared = offset.LengthSquared();
                    if (distanceSquared >= spacing * spacing)
                        continue;
                    if (distanceSquared < 0.0001f)
                    {
                        first.Push.X += first.OverlapPush;
                        second.Push.X += second.OverlapPush;
                        continue;
                    }
                    var distance = MathF.Sqrt(distanceSquared);
                    var push = offset / distance * (1f - distance / spacing);
                    first.Push += push;
                    second.Push -= push;
                }
            }
        }
    }

    private static void Small(Span<SeparationPoint> points)
    {
        if (points.Length < 2)
            return;

        // Two enemies of radius <= 0.5 can only push across the same or adjacent unit cells.
        // Wrapping distant cells into 32 bins only adds candidates. Separate still checks the exact distance.
        const int mask = 31;
        static int Bin(float p) => (int) MathF.Floor(p) & mask;
        static bool IsSmall(in SeparationPoint p) => p.Radius >= 0f && p.Radius <= 0.5f &&
            float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y);

        // Process blocks and bits in index order to preserve each enemy's floating-point sum.
        Span<ulong> xs = stackalloc ulong[mask + 1];
        Span<ulong> ys = stackalloc ulong[mask + 1];
        for (var start = 0; start < points.Length; start += 64)
        {
            var end = Math.Min(start + 64, points.Length);
            var all = ulong.MaxValue >> (64 - (end - start));
            ulong large = 0;
            xs.Clear();
            ys.Clear();
            for (var j = start; j < end; j++)
            {
                ref var point = ref points[j];
                var bit = 1UL << (j - start);
                if (!IsSmall(point))
                {
                    // Bosses and unusual radii must be checked against everyone.
                    large |= bit;
                    continue;
                }

                var x = Bin(point.Position.X);
                var y = Bin(point.Position.Y);
                xs[x] |= bit;
                xs[(x + 1) & mask] |= bit;
                xs[(x - 1) & mask] |= bit;
                ys[y] |= bit;
                ys[(y + 1) & mask] |= bit;
                ys[(y - 1) & mask] |= bit;
            }

            for (var i = 0; i + 1 < end; i++)
            {
                ref var first = ref points[i];
                var hits = IsSmall(first)
                    ? large | (xs[Bin(first.Position.X)] & ys[Bin(first.Position.Y)])
                    : all;
                // Dense groups can skip the bit scan.
                if (hits == all)
                {
                    for (var j = Math.Max(i + 1, start); j < end; j++)
                        Separate(ref first, ref points[j]);
                    continue;
                }

                if (i >= start)
                    hits &= ulong.MaxValue << (i + 1 - start);

                while (hits != 0)
                {
                    var j = start + BitOperations.TrailingZeroCount(hits);
                    hits &= hits - 1;
                    Separate(ref first, ref points[j]);
                }
            }
        }
    }

    private static void SmallCached(Span<SeparationPoint> points)
    {
        if (points.Length < 2)
            return;

        // Two enemies of radius <= 0.5 can only push across the same or adjacent unit cells.
        // Wrapping distant cells into 64 bins only adds candidates. Separate still checks the exact distance.
        const int mask = 63;
        static int Bin(float p) => (int) MathF.Floor(p) & mask;
        static bool IsSmall(in SeparationPoint p) => p.Radius >= 0f && p.Radius <= 0.5f &&
            float.IsFinite(p.Position.X) && float.IsFinite(p.Position.Y);

        // Process blocks and bits in index order to preserve each enemy's floating-point sum.
        Span<ulong> xs = stackalloc ulong[mask + 1];
        Span<ulong> ys = stackalloc ulong[mask + 1];
        for (var start = 0; start < points.Length; start += 64)
        {
            var end = Math.Min(start + 64, points.Length);
            var all = ulong.MaxValue >> (64 - (end - start));
            ulong large = 0;
            xs.Clear();
            ys.Clear();
            for (var j = start; j < end; j++)
            {
                ref var point = ref points[j];
                var bit = 1UL << (j - start);
                if (!IsSmall(point))
                {
                    // Bosses and unusual radii must be checked against everyone.
                    large |= bit;
                    continue;
                }

                var x = Bin(point.Position.X);
                var y = Bin(point.Position.Y);
                xs[x] |= bit;
                xs[(x + 1) & mask] |= bit;
                xs[(x - 1) & mask] |= bit;
                ys[y] |= bit;
                ys[(y + 1) & mask] |= bit;
                ys[(y - 1) & mask] |= bit;
            }

            for (var i = 0; i + 1 < end; i++)
            {
                var first = points[i];
                var hits = IsSmall(first)
                    ? large | (xs[Bin(first.Position.X)] & ys[Bin(first.Position.Y)])
                    : all;
                // Dense groups can skip the bit scan.
                if (hits == all)
                {
                    for (var j = Math.Max(i + 1, start); j < end; j++)
                        Separate(ref first, ref points[j]);
                    points[i].Push = first.Push;
                    continue;
                }

                if (i >= start)
                    hits &= ulong.MaxValue << (i + 1 - start);

                if (hits == 0)
                    continue;

                while (hits != 0)
                {
                    var j = start + BitOperations.TrailingZeroCount(hits);
                    hits &= hits - 1;
                    Separate(ref first, ref points[j]);
                }

                points[i].Push = first.Push;
            }
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static void Separate(ref SeparationPoint first, ref SeparationPoint second)
    {
        var offset = first.Position - second.Position;
        var spacing = (first.Radius + second.Radius) * 0.9f;
        var squared = offset.LengthSquared();
        if (squared >= spacing * spacing)
            return;

        if (squared < 0.0001f)
        {
            first.Push.X += first.OverlapPush;
            second.Push.X += second.OverlapPush;
            return;
        }

        var distance = MathF.Sqrt(squared);
        var push = offset / distance * (1f - distance / spacing);
        first.Push += push;
        second.Push -= push;
    }

    private static void Run(Span<SeparationPoint> p,int mode)
    {
        if (mode == 0)
            CalculateSeparation(p);
        else if (mode == 1)
            Grid(p);
        else if (mode==5)
            SmallCached(p);
        else if (mode==4)
            Small(p);
        else if (Native(ref p[0], (uint)p.Length, (uint)(mode - 2)) != 0 || Error() != 0)
            throw new Exception("native error");
    }

    private static SeparationPoint[] Points(Random rnd, int n, int scenario)
    {
        var pts = new SeparationPoint[n];
        float[] sizes = [ .2f,.25f,.22f,.3f,.3f,.35f,.25f,.3f,.35f,.28f,.38f ];
        for (var i=0;i<n;i++)
        {
            var v = new Vector2(rnd.NextSingle()-.5f, rnd.NextSingle()-.5f);
            var pos = scenario switch
            {
                0 => v * 42f,
                1 => v * 6f + new Vector2(6f*(i%5-2), 8f*(i%3-1)),
                2 => v * 7f,
                3 => v * .25f,
                4 => Vector2.Zero,
                6 => new Vector2(MathF.Cos(i*0.2f), MathF.Sin(i*0.2f)) * (10f + v.X) + new Vector2(-6f,18f),
                7 => new Vector2((i % 5 - 2) * .19f + (i % 9 == 0 ? 32 : 0), (i % 11 - 5) * .11f),
                8 => new Vector2(rnd.Next(-12,12),rnd.Next(-12,12)) + v * .01f,
                _ => new Vector2(2f*rnd.Next(-16,16),2f*rnd.Next(-16,16)) + v * .002f
            };
            pts[i] = new SeparationPoint(pos, scenario == 7 && i % 31 == 0 ? 1.7f : i % 61 == 0 ? .8f : sizes[rnd.Next(sizes.Length)], rnd.Next());
        }
        return pts;
    }

    static void Main(string[] args)
    {
        var handle = NativeLibrary.Load(args[0]);
        Native = Marshal.GetDelegateForFunctionPointer<PushNative>(NativeLibrary.GetExport(handle, "physics_core_horde"));
        Error = Marshal.GetDelegateForFunctionPointer<Trap>(NativeLibrary.GetExport(handle, "physics_core_last_trap_code"));
        if (Marshal.SizeOf<SeparationPoint>() != 24)
            throw new Exception("layout");
        var rnd = new Random(288);
        var verified = 0;
        for (var s=0; s<9; s++)
        foreach (var n in new [] {1,2,5,31,32,33,62,63,64,65,66,100,127,128,129,180,210,255,256,257,270,310,347,370})
        {
            for (var round=0;round<22;round++)
            {
                var start = Points(rnd,n,s);
                var a = start.ToArray();
                Run(a,0);
                for (var mode=1;mode<6;mode++)
                {
                    var b = start.ToArray();
                    Run(b,mode);
                    if (!MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan())))
                    {
                        var error=Enumerable.Range(0,n).FirstOrDefault(i=>a[i].Push!=b[i].Push);
                        throw new Exception($"Mismatch {mode} scenario={s} n={n} at {error} {a[error].Push} vs {b[error].Push}");
                    }
                    verified++;
                }
            }
        }
        Console.WriteLine($"Verified horde outputs={verified}");
        var order = new [] {0,1,2,3,4,5};
        foreach (var n in new [] {32,100,180,270,310})
        foreach (var s in new [] {0,1,2,3,4,5,6,7,8})
        {
            var scenes = Enumerable.Range(0,48).Select(i=>Points(rnd,n,s)).ToArray();
            var work = new SeparationPoint[n];
            var reps = Math.Max(60, 6000000/(n*n));
            for (var r=-4;r<10;r++)
            {
                rnd.Shuffle(order);
                foreach(var m in order)
                {
                    var before=Stopwatch.GetTimestamp();
                    for (var k=0;k<reps;k++)
                    {
                        var p = scenes[k%scenes.Length];
                        p.CopyTo(work.AsSpan());
                        Run(work,m);
                    }
                    var us=Stopwatch.GetElapsedTime(before).TotalMicroseconds/reps;
                    if (r>=0)
                        Console.WriteLine($"Horde n={n} scene={s} r={r} mode={m} us={us:F3}");
                }
            }
        }
    }
}
