#!/bin/sh
# Build the Solid WebUI interfaces into game resources.
#
#   Scripts/sh/buildwebui.sh                  -> build into the staging directory
#   BUILDWEBUI_FINAL=1 Scripts/sh/buildwebui.sh -> emit into Resources
#   Scripts/sh/buildwebui.sh dev ThemePicker  -> run the Vite dev server
#
# Each interface lives in Content.Pirate.Client/_Pirate/WebUI/Ui/src/<Iface>
# and is emitted to Resources/_Pirate/WebUI/<Iface>/ (same layout the resource
# packager picks up; see bridge docstring in Ui/src/lib/bridge.ts for the
# transport contract).
set -eu

here=$(cd "$(dirname "$0")" && pwd)
repo=$(dirname "$(dirname "$here")")
ui="$repo/Content.Pirate.Client/_Pirate/WebUI/Ui"
res="$repo/Resources/_Pirate/WebUI"

cd "$ui"

if [ "${1:-}" = "dev" ]; then
    iface=${2:-ThemePicker}
    TUI_IFACE="$iface" exec npx vite --clearScreen false
fi

for iface in ThemePicker EvidenceBoard; do
    if [ -f "src/$iface/index.html" ]; then
        out="$res/$iface"
        [ "${BUILDWEBUI_FINAL:-}" = "1" ] || out="$ui/dist_resources"
        echo "== buildwebui: $iface -> $out"
        TUI_IFACE="$iface" \
        TUI_OUT_DIR="$out" \
            npx vite build --clearScreen false >/dev/null
        echo "== buildwebui: $iface ok"
    else
        echo "== buildwebui: skip $iface (stub not present)"
    fi
done
