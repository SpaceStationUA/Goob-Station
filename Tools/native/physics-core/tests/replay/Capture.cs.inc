
public static class BvhReplayCapture
{
    private static readonly Dictionary<ulong, int> Trees = new();
    private static BinaryWriter? _writer;
    private static int _next;

    public static void Begin(int hz)
    {
        lock (Trees)
        {
            Trees.Clear();
            _next = 0;
            _writer = new BinaryWriter(File.Create(Environment.GetEnvironmentVariable("BVH_CAPTURE") + "." + hz));
        }
    }

    public static void Finish()
    {
        lock (Trees)
        {
            _writer?.Dispose();
            _writer = null;
        }
    }

    internal static void Invalidate(ulong ptr)
    {
        lock (Trees)
            Trees.Remove(ptr);
    }

    private static void Dump(BinaryWriter writer, ulong ptr, int bytes)
    {
        if (bytes == 0) return;
        var buf = new byte[bytes];
        Marshal.Copy((IntPtr)ptr, buf, 0, bytes);
        writer.Write(buf);
    }

    internal static void Write(ref RawBvhQueryArgs args, int code)
    {
        if (System.Threading.Volatile.Read(ref _writer) == null)
            return;
        lock (Trees)
        {
            var w = _writer;
            if (w == null) return;
            if (code is not (0 or 1))
                throw new InvalidDataException();
            if (!Trees.TryGetValue(args.NodesPtr, out var id))
            {
                id = _next++;
                Trees.Add(args.NodesPtr, id);
                w.Write(-1);
                w.Write(id);
                w.Write(args.NodeCount);
                var length = args.LeafEntityIdsPtr == 0 ? 0 : ((int)args.NodeCount+1)/2;
                w.Write(length);
                Dump(w, args.NodesPtr, checked((int)args.NodeCount * Marshal.SizeOf<BvhNode>()));
                Dump(w, args.LeafEntityIdsPtr, length * 4);
            }
            w.Write(id);
            w.Write(args.QMinX);
            w.Write(args.QMinY);
            w.Write(args.QMaxX);
            w.Write(args.QMaxY);
            w.Write(args.QLayer);
            w.Write(args.QMask);
            w.Write(args.QEntityId);
            w.Write(args.FilterMode);
            w.Write(args.NodeCount);
            w.Write(args.OutCap);
            w.Write(code);
            var count = (uint)Marshal.ReadInt32((IntPtr)args.OutCountPtr);
            w.Write(count);
            Dump(w, args.OutPayloadIdsPtr, checked((int)Math.Min(args.OutCap, count)*4));
        }
    }
}
