// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.Maths;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.CompilerServices;

internal static unsafe class Program
{
    const int N = 8192;
    const float Min = .0003f;
    static readonly float[] Specific = { 20f, 20f, 30f, 200f, 40f, 40f, 10f, 10f, 12f, 34f, 90f, 21f, 300f, 40f, 0f, 0f };
    static readonly float[][] Rows = new float[N][];
    static readonly float[] Buffer = new float[N*16];
    static readonly float[] Results = new float[N];
    static readonly float[] Expected = new float[N];
    [DllImport("heat_ispc", EntryPoint = "heat_ispc")] static extern void Ispc(float* a, float* h, float* o, int n);
    [DllImport("heat_rust", EntryPoint = "heat_rust")] static extern void Rust(float* a, float* h, float* o, int n);
    [DllImport("atmos_core", EntryPoint = "atmos_core_heat_probe")] static extern int Blood(float* a, float* h, float* o, int n);

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Original(float[] gas, float[] heat)
    {
        Span<float> tmp = stackalloc float[gas.Length];
        NumericsHelpers.Multiply(gas, heat, tmp);
        return MathF.Max(NumericsHelpers.HorizontalAdd(tmp), Min);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Fused(float[] gas, float[] heat)
    {
        if (gas.Length != 16 || heat.Length != 16 || NumericsHelpers.Vector256Enabled || !Vector128.IsHardwareAccelerated)
            return Original(gas, heat);
        var g = MemoryMarshal.Cast<float, Vector128<float>>(gas.AsSpan());
        var h = MemoryMarshal.Cast<float, Vector128<float>>(heat.AsSpan());
        var v = Vector128<float>.Zero;
        for (var i=0;i<4;i++)
            v += g[i] * h[i];
        var pairs = Vector128.Shuffle(v, Vector128.Create(1, 0, 3, 2)) + v;
        return MathF.Max(pairs.GetElement(2) + pairs.GetElement(0), Min);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    static float Unroll(float[] gas, float[] heat)
    {
        if (gas.Length != 16 || heat.Length != 16 || NumericsHelpers.Vector256Enabled || !Vector128.IsHardwareAccelerated)
            return Original(gas, heat);
        var g = MemoryMarshal.Cast<float, Vector128<float>>(gas.AsSpan());
        var h = MemoryMarshal.Cast<float, Vector128<float>>(heat.AsSpan());
        var v = Vector128<float>.Zero + g[0] * h[0];
        v += g[1] * h[1];
        v += g[2] * h[2];
        v += g[3] * h[3];
        var pairs = Vector128.Shuffle(v, Vector128.Create(1, 0, 3, 2)) + v;
        return MathF.Max(pairs.GetElement(2) + pairs.GetElement(0), Min);
    }

    static void Pack()
    {
        for (var i = 0; i < N; i++)
            Rows[i].AsSpan().CopyTo(Buffer.AsSpan(16*i,16));
    }

    static void Run(string kind)
    {
        if (kind == "current") { for (var i=0;i<N;i++) Results[i]=Original(Rows[i],Specific); return; }
        if (kind == "vector") { for (var i=0;i<N;i++) Results[i]=Fused(Rows[i],Specific); return; }
        if (kind == "unroll") { for (var i=0;i<N;i++) Results[i]=Unroll(Rows[i],Specific); return; }
        if (kind.EndsWith("-pack")) Pack();
        fixed(float* m=Buffer, h=Specific, o=Results)
        {
            if (kind == "ispc-row") { for(var i=0;i<N;i++) fixed(float* p=Rows[i]) Ispc(p,h,o+i,1); }
            else if (kind == "rust-row") { for(var i=0;i<N;i++) fixed(float* p=Rows[i]) Rust(p,h,o+i,1); }
            else if (kind == "blood-row") { for(var i=0;i<N;i++) fixed(float* p=Rows[i]) Blood(p,h,o+i,1); }
            else if (kind.StartsWith("ispc")) Ispc(m,h,o,N);
            else if (kind.StartsWith("rust")) Rust(m,h,o,N);
            else if (kind.StartsWith("blood")) Blood(m,h,o,N);
        }
    }
    static void Time(string kind)
    {
        Array.Fill(Results, float.NaN);
        Run(kind);
        for(var i=0;i<N;i++)
            if (BitConverter.SingleToInt32Bits(Results[i]) != BitConverter.SingleToInt32Bits(Expected[i]))
                throw new InvalidOperationException($"{kind} mismatch at {i}: {Results[i]} vs {Expected[i]}");
        for(int j=0;j<120;j++) Run(kind);
        var data = new double[201];
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        for(int j=0;j<data.Length;j++)
        {
            long t=Stopwatch.GetTimestamp();
            for(int k=0;k<8;k++) Run(kind);
            data[j]=(Stopwatch.GetTimestamp()-t)*1e9/Stopwatch.Frequency/(8*N);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Array.Sort(data);
        Console.WriteLine($"BENCH {kind} p50={data[100]:F3} p95={data[190]:F3} p99={data[198]:F3} ns/row bytes={allocated} parity={N}");
    }
    static void Main()
    {
        var rng = new Random(417);
        for(int i=0;i<N;i++)
        {
            var row=Rows[i]=new float[16];
            for(int j=0;j<14;j++)
                if(i%7!=0 && (j<2 || i%5==0))
                    row[j]=rng.NextSingle()*MathF.ScaleB(1f, rng.Next(-25,15));
            Expected[i]=Original(row,Specific);
        }
        Pack();
        Console.WriteLine($"hw128={Vector128.IsHardwareAccelerated} hw256={Vector256.IsHardwareAccelerated} hw512={Vector512.IsHardwareAccelerated} robust256={NumericsHelpers.Vector256Enabled}");
        string[] labels={"current","vector","unroll","blood-row","rust-row","ispc-row","blood-many","rust-many","ispc-many","blood-pack","rust-pack","ispc-pack"};
        foreach(var kind in labels) Time(kind);
        foreach(var kind in labels.Reverse()) Time(kind);
    }
}
