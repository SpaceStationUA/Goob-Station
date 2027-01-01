# SPDX-License-Identifier: AGPL-3.0-or-later
"""Verify the actual Blood libraries shipped in a Linux server package."""

import ctypes
from pathlib import Path
import sys
import tempfile
import zipfile


ABIS = {"pvs": 3, "power": 1, "atmos": 1, "path": 1, "physics": 1}


def verify(package, directory):
    libraries = {}
    with zipfile.ZipFile(package) as archive:
        expected = [f"native/lib{core}_core.so" for core in ABIS]
        files = [f.filename for f in archive.infolist()
                 if f.filename.startswith("native/") and not f.is_dir()]
        if sorted(files) != sorted(expected):
            raise ValueError(f"Unexpected native files in {package}: {files}")
        for core, name in zip(ABIS, expected):
            data = archive.read(name)
            if data[:6] != b"\x7fELF\x02\x01" or data[18:20] != b"\x3e\x00":
                raise ValueError(f"{name} is not a little-endian x86-64 ELF")
            path = directory / Path(name).name
            path.write_bytes(data)
            libraries[core] = ctypes.CDLL(str(path))

    # Check exports with all five runtimes loaded in the same process.
    for core, lib in libraries.items():
        prefix = "blood" if core == "pvs" else f"{core}_core"
        trap = getattr(lib, f"{prefix}_last_trap_code")
        version = getattr(lib, f"{core}_core_abi_version")()
        if trap() != 0 or version != ABIS[core]:
            raise ValueError(f"Failed ABI check for {core}, got version {version}")
        print(f"{core} ABI {version} OK")


if __name__ == "__main__":
    with tempfile.TemporaryDirectory() as temp:
        verify(sys.argv[1], Path(temp).resolve())
