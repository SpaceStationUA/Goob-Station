#!/usr/bin/env bash
# SPDX-License-Identifier: AGPL-3.0-or-later
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
NATIVE_ROOT="$SCRIPT_DIR"

RID=""
DO_CHECK=0
DO_TEST=0
DO_STRESS=0

usage() {
  cat <<'EOF'
Usage: Tools/native/build_native.sh [options]

Options:
  --rid <rid>   Host RID (linux-x64, linux-arm64, osx-arm64, osx-x64, win-x64)
  --check       Run `blood check .` for each core
  --test        Run `blood test . --release` for each core
  --stress      Run Python stress suite for each core
  -h, --help    Show this help message
EOF
}

while [[ $# -gt 0 ]]; do
  case "$1" in
    --rid)
      if [[ $# -lt 2 ]]; then
        echo "Missing value for --rid" >&2
        exit 2
      fi
      RID="$2"
      shift 2
      ;;
    --check)
      DO_CHECK=1
      shift
      ;;
    --test)
      DO_TEST=1
      shift
      ;;
    --stress)
      DO_STRESS=1
      shift
      ;;
    -h|--help)
      usage
      exit 0
      ;;
    *)
      echo "Unknown option: $1" >&2
      usage >&2
      exit 2
      ;;
  esac
done

detect_rid() {
  local os arch
  os="$(uname -s)"
  arch="$(uname -m)"
  case "$os:$arch" in
    Linux:x86_64) echo "linux-x64" ;;
    Linux:aarch64|Linux:arm64) echo "linux-arm64" ;;
    Darwin:arm64) echo "osx-arm64" ;;
    Darwin:x86_64) echo "osx-x64" ;;
    MINGW*:x86_64|MSYS*:x86_64|CYGWIN*:x86_64) echo "win-x64" ;;
    *)
      echo "Unsupported host platform: $os:$arch" >&2
      exit 1
      ;;
  esac
}

# This build uses the host compiler. Never label its output as a different architecture.
HOST_RID="$(detect_rid)"
RID="${RID:-$HOST_RID}"
if [[ "$RID" != "$HOST_RID" ]]; then
  echo "Cannot build $RID on $HOST_RID without a cross toolchain." >&2
  exit 2
fi

case "$RID" in
  linux-*)
    EXT="so"
    LIB_PREFIX="lib"
    ;;
  osx-*)
    EXT="dylib"
    LIB_PREFIX="lib"
    ;;
  win-*)
    EXT="dll"
    LIB_PREFIX=""
    ;;
  *)
    echo "Unsupported RID: $RID" >&2
    exit 2
    ;;
esac

if [[ -n "${BLOOD_BIN:-}" ]]; then
  if [[ ! -x "$BLOOD_BIN" ]]; then
    echo "BLOOD_BIN is not executable: $BLOOD_BIN" >&2
    exit 1
  fi
elif command -v blood >/dev/null 2>&1; then
  BLOOD_BIN="$(command -v blood)"
elif [[ -x "$HOME/.blood/bin/blood" ]]; then
  BLOOD_BIN="$HOME/.blood/bin/blood"
else
  echo "Could not locate blood compiler (set BLOOD_BIN or add blood to PATH)." >&2
  exit 1
fi

clang_major_version() {
  local cc="$1"
  local ver
  ver="$("$cc" --version 2>/dev/null | head -n 1 || true)"
  if [[ "$ver" =~ clang[[:space:]]version[[:space:]]([0-9]+)\. ]]; then
    echo "${BASH_REMATCH[1]}"
  else
    echo "0"
  fi
}

if [[ -z "${BLOOD_CC:-}" ]]; then
  for candidate in \
    /opt/homebrew/opt/llvm@20/bin/clang \
    /opt/homebrew/opt/llvm/bin/clang \
    clang-20 clang-19 clang-18 clang-17 clang-16 clang; do
    if command -v "$candidate" >/dev/null 2>&1; then
      resolved="$(command -v "$candidate")"
      major="$(clang_major_version "$resolved")"
      if [[ "$major" -ge 16 ]]; then
        BLOOD_CC="$resolved"
        break
      fi
    fi
  done
fi

if [[ -z "${BLOOD_CC:-}" ]]; then
  echo "Could not locate Clang >= 16 (set BLOOD_CC explicitly)." >&2
  exit 1
fi

export BLOOD_CC

DIST_DIR="$NATIVE_ROOT/dist/$RID"
mkdir -p "$DIST_DIR"

echo "=== Building Blood native cores ==="
echo "RID:      $RID"
echo "BLOOD:    $("$BLOOD_BIN" --version)"
echo "BLOOD_CC: $BLOOD_CC ($("$BLOOD_CC" --version | head -n 1))"
echo "DIST_DIR: $DIST_DIR"

build_core() {
  local dir_name="$1"
  local base_name="$2"
  local stress_mode="$3"
  local core_dir="$NATIVE_ROOT/$dir_name"
  local out_lib="${LIB_PREFIX}${base_name}.${EXT}"
  local out_header="${base_name}.h"

  echo ""
  echo "--- [$dir_name] -> $out_lib ---"
  (
    cd "$core_dir"

    if [[ "$DO_CHECK" -eq 1 ]]; then
      "$BLOOD_BIN" check .
    fi

    if [[ "$DO_TEST" -eq 1 ]]; then
      "$BLOOD_BIN" test . --release
    fi

    # Each status-returning core needs its own trap record. PVS already rejects
    # zero-length results and keeps the original runtime symbol names.
    local runtime_args=()
    if [[ "$stress_mode" != "pvs" ]]; then
      runtime_args=(--rt-prefix "$base_name")
    fi
    "$BLOOD_BIN" build . --release --opt 3 --emit cdylib "${runtime_args[@]}" --emit-header "$out_header" -o "$out_lib"
    cp "$out_lib" "$DIST_DIR/$out_lib"

    if [[ "$DO_STRESS" -eq 1 ]]; then
      case "$stress_mode" in
        pvs)
          python3 tests/direct_stress.py "$core_dir/$out_lib"
          python3 tests/direct_stress.py "$core_dir/$out_lib" --threads 4 --iters 10 --enter
          ;;
        power)
          python3 tests/power_stress.py "$core_dir/$out_lib"
          ;;
        atmos)
          python3 tests/atmos_stress.py "$core_dir/$out_lib"
          ;;
        path)
          python3 tests/path_stress.py "$core_dir/$out_lib"
          ;;
        physics)
          python3 tests/physics_stress.py "$core_dir/$out_lib"
          ;;
        *)
          echo "Unknown stress mode: $stress_mode" >&2
          exit 2
          ;;
      esac
    fi
  )
}

build_core "pvs-core"     "pvs_core"     "pvs"
build_core "power-core"   "power_core"   "power"
build_core "atmos-core"   "atmos_core"   "atmos"
build_core "path-core"    "path_core"    "path"
build_core "physics-core" "physics_core" "physics"

echo ""
echo "=== Staged artifacts in $DIST_DIR ==="
ls -lh "$DIST_DIR"
