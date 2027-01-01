from pathlib import Path
engine = Path("RobustToolbox/Robust.Server/Physics/PhysicsNativeLibrary.cs")
source = engine.read_text()
old = "return CheckedStatus(fn(ref args));"
build = source.index(old,source.index("public int BvhBuild("))
source = source[:build] + "BvhReplayCapture.Invalidate(args.OutNodesPtr);\n        " + source[build:]
start = source.index(old,source.index("public int BvhQueryAabb("))
source = source[:start] + """var status = CheckedStatus(fn(ref args));
        BvhReplayCapture.Write(ref args, status);
        return status;""" + source[start+len(old):]
engine.write_text(source + Path(__file__).with_name("Capture.cs.inc").read_text())
