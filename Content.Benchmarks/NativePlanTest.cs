// SPDX-License-Identifier: AGPL-3.0-or-later

#nullable enable
using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Content.Benchmarks;

public static unsafe class NativePlanTest
{
    public static int Run(string packPath, string dllPath)
    {
        var pack = File.ReadAllBytes(packPath);
        var lib = NativeLibrary.Load(dllPath);
        var versionPtr = NativeLibrary.GetExport(lib, "pvs_core_abi_version");
        var versionFn = (delegate* unmanaged[Cdecl]<uint>)versionPtr;
        Console.WriteLine($"ABI version: {versionFn()}");

        var planPtr = NativeLibrary.GetExport(lib, "pvs_core_plan_pack");
        var planFn = (delegate* unmanaged[Cdecl]<byte*, nuint, byte*, nuint, long>)planPtr;

        var outBuf = new byte[1024 * 1024];
        long written;
        fixed (byte* inPtr = pack)
        fixed (byte* outPtr = outBuf)
        {
            written = planFn(inPtr, (nuint)pack.Length, outPtr, (nuint)outBuf.Length);
        }

        Console.WriteLine($"pvs_core_plan_pack returned {written}");
        if (written <= 0)
            return 1;

        // Compare with the expected list stored at the end of each session in the pack.
        var expected = ReadExpectedFromPack(pack);
        var actual = ReadPlan(outBuf, (int)written);
        Console.WriteLine($"sessions: actual={actual.Count}, expected={expected.Count}");
        var ok = actual.Count == expected.Count;
        for (var s = 0; ok && s < actual.Count; s++)
        {
            ok &= actual[s].Length == expected[s].Length;
            for (var i = 0; ok && i < actual[s].Length; i++)
                ok &= actual[s][i] == expected[s][i];
            Console.WriteLine($"session {s}: actual={actual[s].Length}, expected={expected[s].Length}");
        }

        Console.WriteLine(ok ? "MATCH" : "MISMATCH");
        return ok ? 0 : 2;
    }

    private static System.Collections.Generic.List<uint[]> ReadPlan(byte[] buf, int len)
    {
        var result = new System.Collections.Generic.List<uint[]>();
        var at = 0;
        var sessions = BitConverter.ToUInt32(buf, at); at += 4;
        for (var s = 0; s < sessions; s++)
        {
            var count = (int)BitConverter.ToUInt32(buf, at); at += 4;
            var list = new uint[count];
            for (var i = 0; i < count; i++)
            {
                list[i] = BitConverter.ToUInt32(buf, at);
                at += 4;
            }
            result.Add(list);
        }
        return result;
    }

    private static System.Collections.Generic.List<uint[]> ReadExpectedFromPack(byte[] pack)
    {
        var result = new System.Collections.Generic.List<uint[]>();
        var r = new BinaryReader(new MemoryStream(pack));
        r.ReadBytes(8); // magic
        r.ReadUInt32(); // version
        r.ReadUInt32(); // cur tick
        r.ReadUInt32(); // view size
        r.ReadUInt32(); // chunk size
        var entityCount = r.ReadUInt32();
        r.ReadBytes((int)entityCount * (4 + 4 + 4 + 2 + 1 + 1 + 2));
        var forceCount = r.ReadUInt32();
        r.ReadBytes((int)forceCount * 4);
        var globalCount = r.ReadUInt32();
        r.ReadBytes((int)globalCount * 4);
        var chunkCount = r.ReadUInt32();
        for (var c = 0; c < chunkCount; c++)
        {
            r.ReadBytes(4 + 4 + 1 + 3 + 4);
            var cnt = r.ReadUInt32();
            r.ReadBytes((int)cnt * 4);
        }
        var sessionCount = r.ReadUInt32();
        for (var s = 0; s < sessionCount; s++)
        {
            r.ReadBytes(4 + 4 + 1 + 3 + 4 + 4);
            var forced = r.ReadUInt32(); r.ReadBytes((int)forced * 4);
            var overrides = r.ReadUInt32(); r.ReadBytes((int)overrides * 4);
            var chunks = r.ReadUInt32(); r.ReadBytes((int)chunks * 8);
            var pd = r.ReadUInt32(); r.ReadBytes((int)pd * 16);
            var expCount = r.ReadUInt32();
            var exp = new uint[expCount];
            for (var i = 0; i < expCount; i++) exp[i] = r.ReadUInt32();
            result.Add(exp);
        }
        return result;
    }
}
