# SPDX-License-Identifier: MIT
# RunnerProbe.Marks, sums per measurement block. Time = Stopwatch ticks.
# Bytes = GC.GetAllocatedBytesForCurrentThread over synchronous regions only.
# 70 active NPC count summed over ticks, 71 completed NPC updates
# 72 visits skipped while waiting for a task, 73 other unfinished-job skips
# 74/75 plan queue time/bytes, 76/77 remaining HTN update loop time/bytes
# 78 finished jobs consumed, 79 null results, 80 old plans kept (can overlap 79)
# 81 service queries, 82 operator updates
# 83 blackboard clones, 84 entries copied, 85 bytes allocated by clones
# 86 rollback attempts, 87 primitive Plan calls, 88 external waits, 89 invalid results
# 90/91/92 XenoSlimeCompound new jobs / synchronous Run time / Run bytes
# 93/94/95 animal roots using FoodCompound, same three metrics
# 96/97/98 all other roots, same three metrics
# 99 ticks truncated by npc.max_updates
# 100..105 NearbyFood, 106..111 NearbyDrink, 112..117 other utility queries
#   +0 calls, +1 candidate count after filters, +2/+3 collection time/bytes,
#   +4/+5 scoring and cleanup time/bytes for nonempty queries
# 118 calls to TotalFoodUtilityConditioned, 119 reagent queue pops
# Nested metrics overlap. Run is inside queue, utility can also run in services.
# A job can span blocks. Run timings exclude the time between resumptions.

from pathlib import Path
from textwrap import dedent


root = Path("Content.Server/NPC")
files = {}


def edit(name, number, expected, snippet, mode="before"):
    path = root / name
    if path not in files:
        files[path] = path.read_text(encoding="utf-8").splitlines(keepends=True)
    lines = files[path]
    original = lines[number - 1]
    assert original.strip() == expected, (path, number, expected, original)
    indent = original[:len(original) - len(original.lstrip())]
    code = dedent(snippet).strip("\n")
    code = code.replace("@M", "global::Robust.Shared.GameObjects.RunnerProbe.Marks")
    code = code.replace("@T", "global::System.Diagnostics.Stopwatch.GetTimestamp()")
    code = code.replace("@B", "global::System.GC.GetAllocatedBytesForCurrentThread()")
    code = "".join(indent + line + "\n" if line else "\n" for line in code.splitlines())
    lines[number - 1] = {"before": code + original, "after": original + code, "replace": code}[mode]


htn = "HTN/HTNSystem.cs"
edit(htn, 249, "_planQueue.Process();", """
    @M[70] += _activeNpcs.Count;
    var npcQueueBytes = @B;
    var npcQueueStart = @T;
    _planQueue.Process();
    var npcLoopStart = @T;
    var npcLoopBytes = @B;
    @M[74] += npcLoopStart - npcQueueStart;
    @M[75] += npcLoopBytes - npcQueueBytes;
""", "replace")
edit(htn, 263, "return;", "@M[99] += 1;")
edit(htn, 289, "if (comp.PlanningJob.Status != JobStatus.Finished)", """
    var npcJobStatus = comp.PlanningJob.Status;
    if (npcJobStatus != JobStatus.Finished)
    {
        @M[npcJobStatus == JobStatus.Waiting ? 72 : 73] += 1;
        continue;
    }
    @M[78] += 1;
    if (comp.PlanningJob.Result == null)
        @M[79] += 1;
""", "replace")
edit(htn, 290, "continue;", "", "replace")
edit(htn, 353, "comp.CheckServices = true;", "@M[80] += 1;")
edit(htn, 367, "count = _activeCursor;", """
    @M[76] += @T - npcLoopStart;
    @M[77] += @B - npcLoopBytes;
    @M[71] += updates;
""")
edit(htn, 448, "var serviceTarget = _utility.GetHighestEntity(blackboard, service.Prototype);",
     "@M[81] += 1;")
edit(htn, 455, "status = currentOperator.Update(blackboard, frameTime);", "@M[82] += 1;")

board = "NPCBlackboard.cs"
edit(board, 74, "var dict = new NPCBlackboard(_blackboard.Count);", """
    @M[83] += 1;
    @M[84] += _blackboard.Count;
    var npcCloneBytes = @B;
""")
edit(board, 79, "return dict;", "@M[85] += @B - npcCloneBytes;")

# JobQueue dispatches through IJob. Wrap just the synchronous base.Run() call.
# Do not time Process() across awaits or include any other NPC's work.
job = "HTN/HTNPlanJob.cs"
edit(job, 14, "public sealed class HTNPlanJob : Job<HTNPlan>",
     "public sealed class HTNPlanJob : Job<HTNPlan>, IJob", "replace")
edit(job, 16, "private readonly HTNTask _rootTask;", """
    private readonly int _npcProbeGroup;

    void IJob.Run()
    {
        var npcBytes = @B;
        var npcStart = @T;
        base.Run();
        @M[_npcProbeGroup + 1] += @T - npcStart;
        @M[_npcProbeGroup + 2] += @B - npcBytes;
    }
""")
edit(job, 35, "_rootTask = rootTask;", """
    var npcRoot = rootTask is HTNCompoundTask compound ? compound.Task.Id : string.Empty;
    _npcProbeGroup = npcRoot switch
    {
        "XenoSlimeCompound" => 90,
        "MouseCompound" or "MoproachCompound" or "GlockroachCompound" or
        "RuminantCompound" or "RuminantHostileCompound" or "RoosterCompound" or
        "HenCompound" or "RaptorRoosterCompound" or "RangedRoosterCompound" => 93,
        _ => 96,
    };
    @M[_npcProbeGroup] += 1;
""")
edit(job, 112, "var planTask = primitive.Operator.Plan(_blackboard, Cancellation);",
     "@M[87] += 1;")
edit(job, 123, "planResult = await WaitAsyncTask(planTask);", "@M[88] += 1;")
edit(job, 126, "if (planResult.Valid)", """
    if (!planResult.Valid)
        @M[89] += 1;
""")
edit(job, 236, "tasksToProcess.Clear();", "@M[86] += 1;")

utility = "Systems/NPCUtilitySystem.cs"
edit(utility, 192, "var weh = _proto.Index<UtilityQueryPrototype>(proto);", """
    var npcSlot = proto switch { "NearbyFood" => 100, "NearbyDrink" => 106, _ => 112 };
    @M[npcSlot] += 1;
    var npcQueryBytes = @B;
    var npcQueryStart = @T;
""")
edit(utility, 209, "if (ents.Count == 0)", """
    var npcScoreStart = @T;
    var npcScoreBytes = @B;
    @M[npcSlot + 1] += ents.Count;
    @M[npcSlot + 2] += npcScoreStart - npcQueryStart;
    @M[npcSlot + 3] += npcScoreBytes - npcQueryBytes;
""")
edit(utility, 280, "_entPool.Return(ents);", """
    @M[npcSlot + 4] += @T - npcScoreStart;
    @M[npcSlot + 5] += @B - npcScoreBytes;
""", "after")
edit(utility, 905, "var utilityParams = new FoodUtilityParams(0f, 0f, false);", "@M[118] += 1;")
edit(utility, 921, "while (_reagentQueue.Count > 0) // Pirate: performance", "var npcReagentPops = 0;")
edit(utility, 923, "var quantity = _reagentQueue.Dequeue();", "npcReagentPops++;")
edit(utility, 986, "return utilityParams;", "@M[119] += npcReagentPops;")

# Validate every source anchor before writing any of the four files on the runner.
for filename, edited_lines in files.items():
    filename.write_text("".join(edited_lines), encoding="utf-8")
