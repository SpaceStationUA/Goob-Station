// SPDX-License-Identifier: MIT

using System;
using BenchmarkDotNet.Running;
using BenchmarkDotNet.Configs;
using Robust.Benchmarks.Configs;

namespace Content.Benchmarks
{
    internal static class Program
    {

        public static void Main(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (args[i] != "--quick-client")
                    continue;

                var map = i + 1 < args.Length && !args[i + 1].StartsWith("-")
                    ? args[i + 1]
                    : "delta";
                ClientQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-pvs")
            {
                var count = args.Length > 1 ? int.Parse(args[1]) : 40;
                PvsQuickBench.RunAsync(count).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--dump-pvs-fixture")
            {
                var outDir = args.Length > 1 ? args[1] : "tools/native/pvs-core/fixtures/box-2p";
                PvsFixtureDumper.RunAsync(outDir).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--dump-pvs-planner")
            {
                var outDir = args.Length > 1 ? args[1] : "tools/native/pvs-core/fixtures/box-2p";
                PvsPlannerFixtureDumper.RunAsync(outDir).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--native-plan-test")
            {
                var pack = args.Length > 1 ? args[1] : "tools/native/pvs-core/fixtures/box-2p/planner-0.pack";
                var dll = args.Length > 2 ? args[2] : "tools/native/pvs-core/libpvs_core.dylib";
                Environment.ExitCode = NativePlanTest.Run(pack, dll);
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-power")
            {
                var map = args.Length > 1 ? args[1] : "box";
                PowerQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-atmos")
            {
                var map = args.Length > 1 ? args[1] : "box";
                AtmosQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-stagger")
            {
                var map = args.Length > 1 ? args[1] : "delta";
                ServerTickQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-npc")
            {
                var map = args.Length > 1 ? args[1] : "delta";
                NpcQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-tail")
            {
                var map = args.Length > 1 ? args[1] : "delta";
                MidRoundTailQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

            if (args.Length > 0 && args[0] == "--quick-physics")
            {
                var map = args.Length > 1 ? args[1] : "delta";
                PhysicsQuickBench.RunAsync(map).GetAwaiter().GetResult();
                return;
            }

#if DEBUG
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine("\nWARNING: YOU ARE RUNNING A DEBUG BUILD, USE A RELEASE BUILD FOR AN ACCURATE BENCHMARK");
            Console.WriteLine("THE DEBUG BUILD IS ONLY GOOD FOR FIXING A CRASHING BENCHMARK\n");
            var baseConfig = new DebugInProcessConfig();
#else
            var baseConfig = Environment.GetEnvironmentVariable("ROBUST_BENCHMARKS_ENABLE_SQL") != null
                ? DefaultSQLConfig.Instance
                : DefaultConfig.Instance;
#endif
            var config = ManualConfig.Create(baseConfig);
            config.BuildTimeout = TimeSpan.FromMinutes(5);
            BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config);
        }
    }
}