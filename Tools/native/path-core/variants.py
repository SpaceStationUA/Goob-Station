from pathlib import Path
import shutil
s=Path('solver.blood').read_text()
def stale(s,astar=True):
 a,b=s.split('pub fn bfs_impl')
 k='        let current_g = g_score.read_at(cur_u64)'
 assert a.count(k)==b.count(k)==1
 if astar:
  a=a.replace(k,k+'''
        // Pirate: an older, more expensive heap entry has already been expanded
        // at the improved priority. Keep its pop in the node budget.
        if popped.0 > current_g + octile_distance(end_cx, end_cy, cx, cy) * heuristic_scale {
            continue
        }''')
 b=b.replace(k,k+'''
        // Pirate: the cheaper entry already relaxed every edge. Count this pop
        // towards the node limit but do not scan the same neighbours again.
        if popped.0 > current_g {
            continue
        }''')
 return a+'pub fn bfs_impl'+b
def parent(s):
 return s.replace('        let row = cur_u64 * stride_u64','        let parent_node = came_from.read_at(cur_u64)\n        let row = cur_u64 * stride_u64').replace('            let nb_u64 = nb.to_u64()', '''            if nb == parent_node {
                continue
            }
            let nb_u64 = nb.to_u64()''')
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
for name,t in [('base',s),('stale',stale(s)),('parent',parent(s)),('pop',pop(s)),('combo',pop(stale(s))),('onlyb',stale(s,False))]:
 q=Path('../path-'+name)
 q.mkdir(exist_ok=True)
 for f in Path('.').glob('*.blood'):
  shutil.copy(f,q/f.name)
 (q/'solver.blood').write_text(t)
