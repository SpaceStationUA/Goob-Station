from pathlib import Path
path=Path("Content.IntegrationTests/Tests/Networking/PvsNativeTest.cs")
src=path.read_text()
pos=src.index("            // Pirate: force one native -2 retry.")
src=src[:pos]+"""
            pvsType.GetMethod("ProcessDisconnections", Flags)!.Invoke(pvs, null);
            bool IsPinned(string key) => ((GCHandle)pvsType.GetField(key, Flags)!.GetValue(pvs)!).IsAllocated;
            var all = (IList) pvsType.GetField("_nativeWireWorkersAll", Flags)!.GetValue(pvs)!;
            int PinnedWorkers() => all.Cast<object>().Count(x => ((GCHandle)x.GetType().GetField("PinnedHandle", Flags)!.GetValue(x)!).IsAllocated);
            Assert.That(IsPinned("_nativeDeletionsPin"), Is.True);
            Assert.That(IsPinned("_nativeFragSlicesPin"), Is.True);
            Assert.That(PinnedWorkers(), Is.GreaterThan(0));
            for (var i = 0; i < 2; i++)
            {
                pvsType.GetMethod("ReleaseNativeWirePins", Flags)!.Invoke(pvs, null);
                Assert.That(IsPinned("_nativeDeletionsPin"), Is.False);
                Assert.That(IsPinned("_nativeFragSlicesPin"), Is.False);
                Assert.That(PinnedWorkers(), Is.Zero);
            }

"""+src[pos:]
path.write_text(src)
