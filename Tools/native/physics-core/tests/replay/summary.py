import statistics as s, sys
from pathlib import Path
names = sys.argv[2:]
rows=[list(map(float,line.split()[3:])) for line in Path(sys.argv[1]).read_text().splitlines() if line.startswith("ROUND ")]
assert len(rows)>=20 and all(len(r)==len(names) for r in rows)
for i,name in enumerate(names):
    cpu=[r[i] for r in rows]
    change=[100*(r[i]/r[0]-1) for r in rows]
    print(f'SUMMARY {sys.argv[1]} {name:<12} n={len(rows)} medianCPU={s.median(cpu):.3f}ns paired-median={s.median(change):+.2f}% mean={s.mean(change):+.2f}% wins={sum(x<0 for x in change)}/{len(rows)}')
