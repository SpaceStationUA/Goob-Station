from pathlib import Path
import sys, shutil, subprocess
src=Path(__file__).resolve().parents[2]
for name in sys.argv[2:]:
    root=Path(sys.argv[1])/name
    root.mkdir(parents=True,exist_ok=True)
    for source in src.glob('*.blood'): shutil.copy(source,root/source.name)
    if name in ('orig','control'):
        (root/'solver.blood').write_bytes(subprocess.check_output(['git','show','113e91ff0712:Tools/native/physics-core/solver.blood']))
