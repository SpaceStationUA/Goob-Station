from pathlib import Path
engine=Path("RobustToolbox/Robust.Server/Physics/PhysicsNativeLibrary.cs")
source=engine.read_text()
source+='''
public static class SolverReplayCapture
{
    internal static BinaryWriter? Writer;

    public static void Begin(int hz)
    {
        Writer = new BinaryWriter(File.Create(Environment.GetEnvironmentVariable("SOLVER_CAPTURE") + "." + hz));
    }

    public static void Finish()
    {
        Writer?.Dispose();
        Writer = null;
    }

    internal static void WriteSolver(BinaryWriter w, ref RawIslandSolveArgs args)
    {
        var bytes = MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref args,1));
        if (bytes.Length != 632 || args.DoFinalise != 0)
            throw new InvalidDataException();
        w.Write(bytes[520..]);
        var ptrs = MemoryMarshal.Cast<byte,ulong>(bytes[..520]);
        for (var i=0; i<64; i++)
        {
            var count = i < 6 ? args.TotalIslands : i < 39 ? args.TotalBodies : args.TotalContacts;
            var stride = i is 5 or 22 or 23 or 24 or 35 or 62 or 63 ? 1 : 4;
            var length = ptrs[i] == 0 ? -1 : checked((int)count*stride);
            w.Write(length);
            if (length <= 0)
                continue;
            var buf = new byte[length];
            Marshal.Copy((IntPtr)ptrs[i], buf, 0, length);
            w.Write(buf);
        }
    }
}
'''
engine.write_text(source)
phys=Path('RobustToolbox/Robust.Server/GameObjects/EntitySystems/PhysicsSystem.Native.cs')
code=phys.read_text().replace("if (job.Mode != 1 && !PackIslandRange(", "if (job.Mode != 1 && !(job.Mode == 2 && SolverReplayCapture.Writer != null) && !PackIslandRange(")
assert "SolverReplayCapture.Writer != null" in code
code=code.replace("        _nativeParallel.ProcessNow(job, sliceCount);", """        _nativeParallel.ProcessNow(job, sliceCount);
        if (mode==2 && SolverReplayCapture.Writer is {} output)
            SolverReplayCapture.WriteSolver(output, ref job.BaseArgs);""")
where=code.index('        _nativeParallel.ProcessNow(job, sliceCount);')
phys.write_text(code[:where]+'''
        if (mode==2 && SolverReplayCapture.Writer is {} w)
        {
            w.Write(sliceCount);
            for (var i=0; i<sliceCount; i++)
            {
                var slice = _solverSlices[i];
                if (!PackIslandRange(slice.Start, slice.End, false))
                    throw new InvalidOperationException("Unexpected solver capture failure");
                w.Write(slice.Start);
                w.Write(slice.End);
                w.Write((int)slice.Contacts.Capacity);
            }
            SolverReplayCapture.WriteSolver(w, ref job.BaseArgs);
        }
''' +code[where:])
