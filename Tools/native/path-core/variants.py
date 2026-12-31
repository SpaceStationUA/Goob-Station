from pathlib import Path
import shutil
s=Path('solver.blood').read_text()
def hole(s):
 a=s.index('    let idx = heap_len')
 b=s.index('\n}',a)
 return s[:a]+'''    // Pirate: move only displaced parents. Keep the inserted pair in registers until its final slot.
    let i = heap_len
    while i > 0u64 {
        let parent = (i - 1u64) / 2u64
        let pf = heap_f.read_at(parent)
        if !(f < pf) {
            break
        }
        heap_f.write_at(i, pf)
        heap_node.write_at(i, heap_node.read_at(parent))
        i = parent
    }
    heap_f.write_at(i, f)
    heap_node.write_at(i, node)
    heap_len + 1u64'''+s[b:]
def pop(s):
 a=s.index('            let smallest = left')
 b=s.index('                heap_node.write_at(i,',a)
 return s[:a]+'''            let left_f = heap_f.read_at(left)
            let right_f = if right < new_len { heap_f.read_at(right) } else { left_f }
            let smallest = if right_f < left_f { right } else { left }
            let child_f = if right_f < left_f { right_f } else { left_f }
            if child_f < last_f {
                heap_f.write_at(i, child_f)
'''+s[b:]
def early(s):
 for i in range(2):
  a=s.index('            let tc = tile_cost(',s.index('pub fn '+['astar','bfs'][i]+'_impl'))
  b=s.index('            stamp.write_at',a) if i==0 else s.index('            if !was_stamped {',a)
  k=s[a:b]
  k=k.replace('            let was_stamped = stamp.read_at(nb_u64) == stamp_val\n','').replace('if stamp.read_at(nb_u64) == stamp_val &&','if was_stamped &&').replace('if was_stamped && g >= g_score.read_at(nb_u64)','if was_stamped && g >= known_g')
  s=s[:a]+'''            // Pirate: all traversable edges have nonnegative costs.
            let was_stamped = stamp.read_at(nb_u64) == stamp_val
            let known_g = if was_stamped { g_score.read_at(nb_u64) } else { 0.0f32 }
            if was_stamped && current_g >= known_g {
                continue
            }

'''+k+s[b:]
 return s
def tight(s):
 s=s.replace('fn tile_cost(\n    start_id: u64,','@inline\nfn tile_cost(\n    start_x: f32,\n    start_y: f32,').replace('        center_x.read_at(start_id),\n        center_y.read_at(start_id),','        start_x,\n        start_y,')
 a=s.index('        let current_g',s.index('pub fn bfs_impl('))
 s=s[:a]+'''        let cx = center_x.read_at(cur_u64)
        let cy = center_y.read_at(cur_u64)
'''+s[a:]
 return s.replace('let tc = tile_cost(\n                cur_u64,','let tc = tile_cost(\n                cx,\n                cy,').replace('((req_layer.to_u32() & end_mask.to_u32()) != 0u32)\n        || ((req_mask.to_u32() & end_layer.to_u32()) != 0u32)','((req_layer.to_u32() & end_mask.to_u32()) | (req_mask.to_u32() & end_layer.to_u32())) != 0u32')
h=hole(s)
both=pop(h)
def skip(s):
 return s.replace('(nb_flags & FLAG_INVALID)', '(nb_flags & (FLAG_INVALID | FLAG_SPACE))')
def near(s):
 return s.replace('if was_stamped && current_g >= known_g {', 'if was_stamped && current_g >= known_g && current_g - current_g == 0.0f32 {')
for name,t in [('base',s),('hole',h),('early',early(h)),('simple',early(s)),('skip',skip(early(h))),('fast',skip(tight(early(h)))),('near',near(early(h)))]:
 q=Path('../path-'+name)
 q.mkdir(exist_ok=True)
 for f in Path('.').glob('*.blood'):
  shutil.copy(f,q/f.name)
 (q/'solver.blood').write_text(t)
