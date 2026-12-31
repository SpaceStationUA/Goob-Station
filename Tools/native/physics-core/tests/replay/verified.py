from pathlib import Path
import sys, shutil, subprocess
src=Path(__file__).resolve().parents[2]
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'):
        shutil.copy(source,root/source.name)
    if name in ('orig','control'):
        (root/'bvh.blood').write_bytes(subprocess.check_output(['git','show','cc952826d306d0c5f47b32407613ed8096670942:Tools/native/physics-core/bvh.blood']))
