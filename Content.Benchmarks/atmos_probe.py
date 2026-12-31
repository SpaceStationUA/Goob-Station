# SPDX-License-Identifier: MIT
# Pirate CI probe for 08975f39. Run from the repository root after duration.py.
# RunnerProbe.Marks are block totals unless marked max. All times are Stopwatch ticks.
#  0..9  Inclusive stage time in AtmosphereProcessingState order
#        Revalidate, TileEqualize, ActiveTiles, ExcitedGroups, HighPressureDelta,
#        DeltaPressure, Hotspots, Superconductivity, PipeNet, AtmosDevices.
# 10..19 Stage invocations including resumed work, excluding timer waits.
# 20..29 Stage interruptions due to time budget, in the same order.
# 30/31  ActiveTiles.Count at fresh TileEqualize/ActiveTiles stage entry.
# 32     Max ActiveTiles.Count at fresh ActiveTiles entry on one grid.
# 33/34/35 Excited groups processed / total group tiles / max group size.
# 36/37  Groups entering with zero breakdown / dismantle cooldown.
# 38/39  Group breakdown / deactivation calls.
# 40/41  Group tiles before breakdown / deactivation.
# 42..46 LINDA batches / active tiles / packed slots / initial groups / full batches.
# 47..50 LINDA validated outputs, modified / reactions / new groups / pressure events.
# 51..56 LINDA time, pack / Blood / trap+validate / scatter / group sync / replay.
# 57     LINDA slots flagged TileActivated before replay.
# 58..61 Monstermos zones / packed slots / modified slots / pressure slots.
# 62..65 Monstermos time, pack / Blood / trap+validate / scatter+neighbor activation.
# 66..68 DeltaPressure time, cache+fill / Blood / trap+validate.
# 69     DeltaPressure input entries.
# Kernel and validation times include failed calls. Output counters require success.
# Subphase times are included in the corresponding stage totals.

import os
from pathlib import Path
from textwrap import dedent, indent

if os.environ.get("GITHUB_ACTIONS") != "true":
    raise SystemExit("The atmosphere probe only runs on GitHub Actions.")

directory = Path("Content.Server/Atmos/EntitySystems")
marks = "global::Robust.Shared.GameObjects.RunnerProbe.Marks"
now = "global::System.Diagnostics.Stopwatch.GetTimestamp()"


class Insertions:
    """Anchor edits on original lines, including the single-line fallback probes."""

    def __init__(self, name):
        self.path = directory / f"AtmosphereSystem.{name}.cs"
        self.lines = self.path.read_text(encoding="utf-8").splitlines(keepends=True)
        self.edits = {}

    def at(self, line, marker, code, *, after=False):
        original = self.lines[line - 1]
        assert original.strip().startswith(marker), (self.path, line, marker, original)
        position = line if after else line - 1
        assert position not in self.edits, (self.path, line)
        spaces = original[:len(original) - len(original.lstrip())]
        self.edits[position] = indent(dedent(code).strip("\n"), spaces) + "\n"

    def write(self):
        for position, code in sorted(self.edits.items(), reverse=True):
            self.lines.insert(position, code)
        self.path.write_text("".join(self.lines), encoding="utf-8")


p = Insertions("Processing")
n = Insertions("Native")
stages = [s.strip().rstrip(",") for s in p.lines[933:944]]
assert stages == [
    "Revalidate", "TileEqualize", "ActiveTiles", "ExcitedGroups", "HighPressureDelta",
    "DeltaPressure", "Hotspots", "Superconductivity", "PipeNet", "AtmosDevices", "NumStates",
], stages

# Capture the state before dispatch. Most cases advance it before returning.
p.at(783, "switch (atmosphere.State)", f"""
    var ageState = (int)atmosphere.State;
    var ageFresh = !atmosphere.ProcessingPaused;
    if (ageFresh && atmosphere.State == AtmosphereProcessingState.TileEqualize)
        {marks}[30] += atmosphere.ActiveTiles.Count;
    if (ageFresh && atmosphere.State == AtmosphereProcessingState.ActiveTiles)
    {{
        var ageActive = atmosphere.ActiveTiles.Count;
        {marks}[31] += ageActive;
        if (ageActive > {marks}[32])
            {marks}[32] = ageActive;
    }}
    var ageStageStart = {now};
    try
    {{
""")
p.at(901, "}", f"""
    }}
    finally
    {{
        var ageElapsed = {now} - ageStageStart;
        if ((uint)ageState < 10u)
        {{
            {marks}[ageState] += ageElapsed;
            {marks}[10 + ageState] += 1;
            if (atmosphere.ProcessingPaused)
                {marks}[20 + ageState] += 1;
        }}
    }}
""", after=True)

# Use the existing queue traversal and publish once on exit, including early returns.
p.at(437, "while (gridAtmosphere.CurrentRunExcitedGroups.TryDequeue", """
    long ageGroups = 0, ageTiles = 0, agePeak = 0;
    long ageResetBreak = 0, ageResetDismantle = 0;
    long ageBreak = 0, ageDeactivate = 0, ageBreakTiles = 0, ageDeactivateTiles = 0;
    try
    {
""")
p.at(439, "excitedGroup.BreakdownCooldown++;", """
    var ageSize = excitedGroup.Tiles.Count;
    ageGroups++;
    ageTiles += ageSize;
    if (ageSize > agePeak) agePeak = ageSize;
    if (excitedGroup.BreakdownCooldown == 0) ageResetBreak++;
    if (excitedGroup.DismantleCooldown == 0) ageResetDismantle++;
""")
for line, method, counter in [
    (443, "ExcitedGroupSelfBreakdown(", "ageBreak"),
    (445, "DeactivateGroupTiles(", "ageDeactivate"),
]:
    p.at(line, method, f"{{\n    {counter}++;\n    {counter}Tiles += ageSize;")
    p.at(line, method, "}", after=True)
p.at(456, "}", f"""
    }}
    finally
    {{
        {marks}[33] += ageGroups;
        {marks}[34] += ageTiles;
        if (agePeak > {marks}[35]) {marks}[35] = agePeak;
        {marks}[36] += ageResetBreak;
        {marks}[37] += ageResetDismantle;
        {marks}[38] += ageBreak;
        {marks}[39] += ageDeactivate;
        {marks}[40] += ageBreakTiles;
        {marks}[41] += ageDeactivateTiles;
    }}
""", after=True)

# Time the original native call and the original trap/validation expression exactly once.
for line, kernel, validator, index in [
    (1006, "LindaStep", "Linda", 52),
    (1485, "EqualizeZone", "Monstermos", 63),
    (2012, "DeltaPressure", "Pressure", 67),
]:
    n.at(line, f"var rc = _native{kernel}!(ref args);", f"var ageCall = {now};")
    n.at(line + 1, f"if (_readTrap?.Invoke() is > 0 || (rc == 0 && !Valid{validator}Output(",
         f"var ageReturned = {now};")
    n.at(line + 3, "if (rc != 0)", f"""
        var ageChecked = {now};
        {marks}[{index}] += ageReturned - ageCall;
        {marks}[{index + 1}] += ageChecked - ageReturned;
    """)

n.at(952, "PackLindaBatch(buf, atmosphere,", f"var agePack = {now};")
n.at(953, "var completed = true;", f"""
    {marks}[51] += {now} - agePack;
    {marks}[42] += 1;
    {marks}[43] += activeCount;
    {marks}[44] += tileCount;
    {marks}[45] += initialGroupCount;
    if (activeCount == LagCheckIterations + 1) {marks}[46] += 1;
""")
n.at(1019, "_nativeLindaRuns++;", f"""
    {marks}[47] += buf.OutCounts[0];
    {marks}[48] += buf.OutCounts[1];
    {marks}[49] += buf.OutCounts[2];
    {marks}[50] += buf.OutCounts[3];
""")
n.at(1041, "// 1. Scatter modified tile gases", f"var ageScatter = {now};")
n.at(1097, "// 2. Sync excited groups", f"var ageSync = {now};")
n.at(1163, "// Replay ProcessCell in queue order.", f"""
    var ageReplay = {now};
    var ageActivated = pendingActivations;
""")
n.at(1210, "return true;", f"""
    var ageReplayed = {now};
    {marks}[54] += ageSync - ageScatter;
    {marks}[55] += ageReplay - ageSync;
    {marks}[56] += ageReplayed - ageReplay;
    {marks}[57] += ageActivated;
""")

n.at(1479, "PackMonstermosZone(buf, _monstermosZoneTiles,", f"var agePack = {now};")
n.at(1481, "if (useBlood)", f"""
    {marks}[62] += {now} - agePack;
    {marks}[58] += 1;
    {marks}[59] += tileCount;
""")
n.at(1500, "_nativeMonstermosRuns++;", f"""
    {marks}[60] += buf.OutCounts[0];
    {marks}[61] += buf.OutCounts[1];
""")
n.at(1508, "for (var i = 0; i < tileCount; i++)", f"var ageCommit = {now};")
n.at(1545, "}", f"{marks}[65] += {now} - ageCommit;", after=True)

n.at(2004, "var cache = EnsureDeltaPressureCache(atmosphere,", f"var agePack = {now};")
n.at(2006, "var buf = cache.Buffers;", f"""
    {marks}[66] += {now} - agePack;
    {marks}[69] += count;
""")

# Validate both source files before writing either of them.
p.write()
n.write()
