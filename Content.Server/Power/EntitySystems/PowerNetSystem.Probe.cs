// SPDX-License-Identifier: AGPL-3.0-or-later

using System.IO;
using System.Runtime.InteropServices;
using Content.Server._Pirate.Native;
using Content.Server.Power.Pow3r;
using Timestamp = System.Diagnostics.Stopwatch;

namespace Content.Server.Power.EntitySystems;

public sealed partial class PowerNetSystem
{
    private static void AssertSame<T>(T[] x, T[] y, int count = -1) where T : unmanaged
    {
        if (count < 0)
            count = x.Length;
        if (!MemoryMarshal.AsBytes(x.AsSpan(0, count)).SequenceEqual(MemoryMarshal.AsBytes(y.AsSpan(0, count))))
            throw new InvalidOperationException($"Changed output: {typeof(T)} count={count}");
    }

    public void RunProbe(string map, bool churn, Action step)
    {
        PrepareSoAForTick();
        var soa = _powerState.SoA;
        var real = _nativeTick;
        var realTrap = _readTrap;
        var names = new[] { "base", "flags", "four", "both", "stats", "combined" };
        var kernels = new PowerCoreTickDelegate[names.Length];
        var traps = new BloodRuntime.ReadTrap[names.Length];
        var seed = new PowerSoA.ShadowBuffers(soa);
        var expected = new PowerSoA.ShadowBuffers(soa);
        var check = new PowerSoA.ShadowBuffers(soa);
        var process = System.Diagnostics.Process.GetCurrentProcess();
        var order = new int[names.Length];
        Console.WriteLine($"PowerProbeMap {map} churn={churn} active={soa.ActiveNetsCount} netCap={soa.NetStats.Length} load={soa.AliveLoadsCount} batteries={soa.AliveBatteriesCount}");
        for (var i = 0; i < names.Length; i++)
        {
            var file = names[i] switch { "stats" => "base", "combined" => "flags", _ => names[i] };
            var handle = NativeLibrary.Load(Path.Combine(Environment.GetEnvironmentVariable("POWER_LIBS")!, file + ".so"));
            if (!BloodRuntime.TryBind(handle, "power_core", out traps[i]))
                throw new InvalidOperationException("trap export");
            kernels[i] = Marshal.GetDelegateForFunctionPointer<PowerCoreTickDelegate>(NativeLibrary.GetExport(handle,"power_core_tick"));
            BloodRuntime.Retain(handle);
        }

        var verified = 0;
        var rng = new Random(20261231);
        for (var r = -4; r < 18; r++)
        {
            var hz = r % 3 == 0 ? 45 : r % 3 == 1 ? 30 : 20;
            var dt = 1f / hz;
            for (var h = 0; h < 16; h++)
            {
                step();
                Update(dt);
                PrepareSoAForTick();
                for (var i = 0; i < 4; i++)
                {
                    var c = i == 0 ? expected : check;
                    c.CopyFrom(soa);
                    var args = c.BuildTickArgs(soa, dt, forceValidate: h == 0);
                    if (kernels[i](ref args) != 0 || traps[i]() != 0)
                        throw new InvalidOperationException("Bad tick");
                    if (i != 0)
                    {
                        AssertSame(expected.LoadReceiving, c.LoadReceiving);
                        AssertSame(expected.Supplies, c.Supplies);
                        AssertSame(expected.Batteries, c.Batteries);
                        AssertSame(expected.NetStats, c.NetStats);
                        AssertSame(expected.LoadPrevRecv, c.LoadPrevRecv);
                        AssertSame(expected.BatPrevSupply, c.BatPrevSupply);
                        AssertSame(expected.OutCounts, c.OutCounts);
                        AssertSame(expected.OutChangedLoads, c.OutChangedLoads, (int)c.OutCounts[0]);
                        AssertSame(expected.OutChangedBatSupply, c.OutChangedBatSupply, (int)c.OutCounts[1]);
                        verified++;
                    }
                }
            }
            seed.CopyFrom(soa);
            for (var i = 0; i < names.Length; i++)
                order[i] = i;
            rng.Shuffle(order);
            foreach (var m in order)
            {
                seed.RestoreAfterFailure(soa);
                _nativeTick = kernels[m];
                _readTrap = traps[m];
                _scratchStats = m >= 4;
                const int n = 1200;
                var cpu = process.TotalProcessorTime;
                var t0 = Timestamp.GetTimestamp();
                for (var j = 0; j < n; j++)
                {
                    if (!TryRunBloodSolver(dt))
                        throw new InvalidOperationException("fallback");
                }
                var elapsed = Timestamp.GetElapsedTime(t0).TotalMicroseconds / n;
                var cpuUs = (process.TotalProcessorTime - cpu).TotalMicroseconds / n;
                var temp = new PowerSoA.ShadowBuffers(soa);
                temp.CopyFrom(soa);
                var args = temp.BuildTickArgs(soa, dt);
                t0 = Timestamp.GetTimestamp();
                for (var j = 0; j < n; j++)
                {
                    if (_nativeTick(ref args) != 0 || _readTrap() != 0)
                        throw new InvalidOperationException("Bad kernel");
                }
                var kernel = Timestamp.GetElapsedTime(t0).TotalMicroseconds / n;
                if (r >= 0)
                    Console.WriteLine($"PowerProbe {map} churn={churn} r={r} hz={hz} mode={names[m]} us={elapsed:F3} cpuUs={cpuUs:F3} kernel={kernel:F3}");
            }
            seed.RestoreAfterFailure(soa);
            _nativeTick = real;
            _readTrap = realTrap;
            _scratchStats = false;
        }
        Console.WriteLine($"PowerMatch {map} churn={churn} verified={verified}");
    }
}
