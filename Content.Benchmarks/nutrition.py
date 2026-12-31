# SPDX-License-Identifier: MIT
from pathlib import Path
def save(p,s):
    s=s.replace('@trial','global::Robust.Shared.GameObjects.RunnerProbe.FoodTrial').replace('@mark','global::Robust.Shared.GameObjects.RunnerProbe.Marks')
    s=s.replace('@ns','System.Diagnostics.Stopwatch.GetTimestamp()').replace('@gc','System.GC.GetAllocatedBytesForCurrentThread()')
    p.write_text(s)
p=Path('Content.Server/NPC/Systems/NPCUtilitySystem.cs')
s=p.read_text()
marker='                if (!_ingestion.CanConsume(owner, targetUid))'
assert s.count(marker)==2
s=s.replace(marker, '''                var checkTime = @ns;
                var checkBytes = @gc;
                var resultEdible = _ingestion.CanConsume(owner, targetUid);
                @mark[120]++;
                @mark[121] += @ns - checkTime;
                @mark[122] += @gc - checkBytes;
                if (!resultEdible)''')
for typ in ['food','drink']:
    marker='                var '+typ+'Utility = TotalFoodUtilityConditioned(targetUid, owner, ref metabolizers); // Pirate'
    assert s.count(marker)==1
    s=s.replace(marker,'''                var scoreTime = @ns;
                var scoreBytes = @gc;
'''+marker+'''
                @mark[123] += @ns - scoreTime;
                @mark[124] += @gc - scoreBytes;''')
marker='                            metabolizers ??= _body.GetBodyOrganEntityComps<MetabolizerComponent>(consumer);'
assert s.count(marker)==1
s=s.replace(marker,'''                            if (metabolizers == null)
                            {
                                var elapsed = @ns;
                                var used = @gc;
                                metabolizers = _body.GetBodyOrganEntityComps<MetabolizerComponent>(consumer);
                                @mark[125]++;
                                @mark[126] += @ns-elapsed;
                                @mark[127] += @gc-used;
                            }''')
marker='''                        if (metabolizingOrgan != null &&
                            !_metabolizer.CanMetabolizeEffect(consumer, metabolizingOrgan.Value, solutionComp.Value, effect.Conditions))
                            continue;'''
assert s.count(marker)==1
s=s.replace(marker,'''                        if (metabolizingOrgan != null)
                        {
                            var used = @gc;
                            var allowed = _metabolizer.CanMetabolizeEffect(consumer, metabolizingOrgan.Value, solutionComp.Value, effect.Conditions);
                            @mark[128]++;
                            @mark[129] += @gc-used;
                            if (!allowed)
                                continue;
                        }''')
s=s.replace('                            _reagentQueue.Enqueue(new ReagentQuantity(newReagent.Reagent,','                            @mark[130]++;\n                            _reagentQueue.Enqueue(new ReagentQuantity(newReagent.Reagent,')
save(p,s)
p=Path('Content.Shared/Chemistry/EntitySystems/SharedSolutionContainerSystem.cs')
s=p.read_text()
marker='ContainerSystem.TryGetContainer(container, $"solution@{name}", out var solutionContainer)'
assert s.count(marker)==1
s=s.replace(marker,'ContainerSystem.TryGetContainer(container, KeyForTrial(name), out var solutionContainer)')
marker='public abstract partial class SharedSolutionContainerSystem : EntitySystem\n{'
assert s.count(marker)==1
s=s.replace(marker,marker+'''
    private static string KeyForTrial(string name)
    {
        var v = name switch { "food" => 0, "drink" => 1, _ => 2 };
        @mark[131+v]++;
        var start = @gc;
        var key = (@trial & 1) == 0 ? $"solution@{name}" : name switch
        {
            "food" => "solution@food",
            "drink" => "solution@drink",
            _ => $"solution@{name}",
        };
        @mark[134+v] += @gc-start;
        return key;
    }
''')
save(p,s)
p=Path('Content.Server/EntityConditions/Conditions/MetabolizerTypesEntityConditionSystem.cs')
s=p.read_text()
marker='        args.Result = entity.Comp.MetabolizerTypes.Overlaps(args.Condition.Type);'
assert s.count(marker)==1
s=s.replace(marker,'''        var before = @gc;
        if ((@trial & 2) == 0)
        {
            args.Result = entity.Comp.MetabolizerTypes.Overlaps(args.Condition.Type);
        }
        else
        {
            args.Result = false;
            foreach (var type in args.Condition.Type)
            {
                if (!entity.Comp.MetabolizerTypes.Contains(type)) continue;
                args.Result = true;
                break;
            }
        }
        @mark[137]++;
        @mark[138] += @gc - before;''')
save(p,s)
p=Path('Content.Shared/Nutrition/EntitySystems/IngestionSystem.Blockers.cs')
s=p.read_text()
for i,marker in enumerate(('            _popup.PopupClient(Loc.GetString("ingestion-try-use-is-empty"', '        _popup.PopupClient(Loc.GetString("edible-has-used-storage"')):
    s=s.replace(marker, '        @mark['+str(139+i)+']++;\n'+marker)
save(p,s)
