"""Manual PVS capacity experiments. Produce independent release packages for the same workload."""
from pathlib import Path
import sys
import shutil

root = Path(sys.argv[1])
src = Path('Tools/native/pvs-core')
orig = (src / 'direct.blood').read_text()

def make(label, before, cap="capacity", states=None):
    dst = root / label
    shutil.copytree(src,dst,ignore=shutil.ignore_patterns(".blood","libpvs_core.so","pvs_core.h"))
    source = orig.replace("    let run = DirectRun {", before + "    let run = DirectRun {")
    source = source.replace("indices: Vec.with_capacity<u32>(256)", f"indices: Vec.with_capacity<u32>({cap})")
    if states:
        source = source.replace("states: Vec.new<PlanEntry>()", f"states: Vec.with_capacity<PlanEntry>({states})")
    (dst / 'direct.blood').write_text(source)

hint = """    // Pirate: estimate a viewer's initial list from the average size of the packed chunks.
    let capacity = 256u64
    if chunk_count != 0u32 {
        let estimate = chunk_inputs.len() * contents_len.to_u64() / chunk_count.to_u64()
        let wanted = estimate + (estimate >> 3u64)
        if wanted > 256u64 {
            capacity = if wanted > 4096u64 { 4096u64 } else { wanted }
        }
    }
"""
precise = """    let capacity = 256u64
    let source = std.ffi.Ptr.from_raw<RawChunkInfo>(chunks_addr)
    let limit = (view_size + chunk_size) / 2.0f32
    for j in 0..chunk_inputs.len() {
        let cid = chunk_inputs[j].0.to_u64()
        if cid < chunk_count.to_u64() {
            let c = source.read_at(cid)
            let n = if chunk_inputs[j].1 <= limit { c.contents_count } else { c.lod0 }
            capacity += n.to_u64()
            if capacity > 8192u64 {
                capacity = 8192u64
                break
            }
        }
    }
"""
make('fixed','',cap='4096u64')
make('hinted',hint)
make('precise',precise)
make('state',hint,states='64u64')
make('first-packet',hint + """    let state_count = if requested_full || from_tick == 0u32 { capacity } else { 64u64 }
""",states='state_count')
