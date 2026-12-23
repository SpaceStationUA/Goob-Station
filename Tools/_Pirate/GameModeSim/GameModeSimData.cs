#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Content.Goobstation.Server.Pirates.GameTicking.Rules;
using Content.Goobstation.Server.StationEvents.Components;
using Content.Goobstation.Server.StationEvents.Metric;
using Content.Goobstation.Server.StationEvents.SecretPlus;
using Content.Goobstation.Shared.StationEvents;
using Content.Pirate.Server.GameTicking.Rules.Components;
using Content.Pirate.Server.SecretTP.Components;
using Content.Server.Antag.Components;
using Content.Server.GameTicking.Presets;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Psionics.Glimmer;
using Content.Server.StationEvents.Components;
using Content.Shared.Antag;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.GameTicking.Components;
using Content.Shared.Random;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Storage;
using Content.Shared.Tag;
using Robust.Shared.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Pirate.GameModeSim;

public sealed class GameModeSimData
{
    public readonly Dictionary<string, SimRule> Rules = new();
    public readonly List<SimRule> StationEvents = new();
    public readonly Dictionary<string, EntityTableSelector> Tables = new();
    public readonly Dictionary<string, Dictionary<string, float>> WeightTables = new();
    public readonly Dictionary<string, HashSet<string>> IncompatibleModes = new();
    public readonly Dictionary<string, List<string>> JobDepartments = new();
    public readonly Dictionary<string, SimPreset> Presets = new();

    public readonly Dictionary<string, StoryPrototype> Stories = new();
    public readonly Dictionary<string, StoryBeatPrototype> Beats = new();
    public readonly Dictionary<string, AntagPoolPrototype> AntagPools = new();
    public readonly Dictionary<string, AntagThreatPrototype> ThreatTables = new();
    public readonly List<DirectorEventGroupPrototype> EventGroups = new();

    public static GameModeSimData Extract(IPrototypeManager protos, IComponentFactory factory, IEnumerable<string> presetIds)
    {
        var data = new GameModeSimData();

        foreach (var proto in protos.EnumeratePrototypes<EntityPrototype>())
        {
            if (proto.Abstract || !proto.TryComp<GameRuleComponent>(out var gameRule, factory))
                continue;

            var rule = ExtractRule(proto, gameRule, protos, factory);
            data.Rules[rule.Id] = rule;
            if (rule.Event != null)
                data.StationEvents.Add(rule);
        }

        // Ransom rules inherit antag counts from their spawn rule.
        foreach (var rule in data.Rules.Values)
        {
            if (rule.Antags != null || rule.SpawnsRule is not { } spawnId
                || !data.Rules.TryGetValue(spawnId, out var spawn) || spawn.Antags == null)
                continue;

            rule.Antags = spawn.Antags.Select(def => new SimAntagDef
            {
                Min = def.Min,
                Max = def.Max,
                MinRange = def.MinRange,
                MaxRange = def.MaxRange,
                PlayerRatio = def.PlayerRatio,
                ChaosScore = def.ChaosScore,
                PickPlayer = def.PickPlayer,
                HasSpawner = def.HasSpawner,
                Synthetic = true,
                FirstRole = def.FirstRole,
                MindRoleAntags = def.MindRoleAntags,
                Label = def.Label,
            }).ToList();
        }

        foreach (var table in protos.EnumeratePrototypes<EntityTablePrototype>())
            data.Tables[table.ID] = table.Table;

        foreach (var weights in protos.EnumeratePrototypes<WeightedRandomPrototype>())
            data.WeightTables[weights.ID] = new Dictionary<string, float>(weights.Weights);

        foreach (var incompatible in protos.EnumeratePrototypes<IncompatibleGameModesPrototype>())
            data.IncompatibleModes[incompatible.ID] = new HashSet<string>(incompatible.Modes);

        foreach (var story in protos.EnumeratePrototypes<StoryPrototype>())
            data.Stories[story.ID] = story;

        foreach (var beat in protos.EnumeratePrototypes<StoryBeatPrototype>())
            data.Beats[beat.ID] = beat;

        foreach (var pool in protos.EnumeratePrototypes<AntagPoolPrototype>())
            data.AntagPools[pool.ID] = pool;

        foreach (var table in protos.EnumeratePrototypes<AntagThreatPrototype>())
            data.ThreatTables[table.ID] = table;

        data.EventGroups.AddRange(protos.EnumeratePrototypes<DirectorEventGroupPrototype>());

        foreach (var department in protos.EnumeratePrototypes<DepartmentPrototype>())
        {
            foreach (var job in department.Roles)
            {
                if (!data.JobDepartments.TryGetValue(job.Id, out var list))
                    data.JobDepartments[job.Id] = list = new List<string>();
                list.Add(department.ID);
            }
        }

        foreach (var presetId in presetIds)
        {
            var preset = FindPreset(protos, presetId)
                ?? throw new ArgumentException($"Unknown game preset '{presetId}'");
            data.Presets[presetId] = ExtractPreset(preset, protos, factory);
        }

        return data;
    }

    // Include ghost roles without AntagSelection in antag counts.
    public void AddGhostRoleSpawns(Dictionary<string, int> rules)
    {
        foreach (var (id, count) in rules)
        {
            if (!Rules.TryGetValue(id, out var rule) || rule.Antags != null)
                continue;

            rule.Antags =
            [
                new SimAntagDef
                {
                    Min = count,
                    Max = count,
                    PlayerRatio = 1,
                    PickPlayer = false,
                    HasSpawner = true,
                    Synthetic = true,
                    Label = id.EndsWith("Spawn", StringComparison.Ordinal) ? id[..^"Spawn".Length] : id,
                },
            ];
        }
    }

    private static GamePresetPrototype? FindPreset(IPrototypeManager protos, string id)
    {
        if (protos.TryIndex<GamePresetPrototype>(id, out var preset))
            return preset;

        return protos.EnumeratePrototypes<GamePresetPrototype>()
            .FirstOrDefault(p => p.Alias.Any(a => string.Equals(a, id, StringComparison.OrdinalIgnoreCase)));
    }

    private static SimPreset ExtractPreset(GamePresetPrototype preset, IPrototypeManager protos, IComponentFactory factory)
    {
        var sim = new SimPreset { Id = preset.ID };
        foreach (var ruleId in preset.Rules)
        {
            var proto = protos.Index(ruleId);
            if (proto.TryComp<SecretPlusComponent>(out var plus, factory))
            {
                sim.Chaos.Add(ChaosFrom(proto, plus.MinStartingChaos, plus.MaxStartingChaos, plus.LivingChaosChange,
                    plus.DeadChaosChange, plus.ChaosChangeVariationMin, plus.ChaosChangeVariationMax,
                    plus.ChaosChangeVariationExponent, plus.ChaosOffset, plus.ChaosExponent, plus.ChaosMatching,
                    plus.ChaosThreshold, plus.SpeedRamping, plus.NoRoundstartAntags, plus.IgnoreTimings,
                    plus.IgnoreIncompatible, plus.DisallowedEvents.Select(e => e.Id), plus.EventIntervalMin,
                    plus.EventIntervalMax, plus.PrimaryAntagsWeightTable, plus.RoundStartAntagsWeightTable,
                    plus.PrimaryAntagChaosBias, salt: false, factory));
            }
            else if (proto.TryComp<SecretSaltPlusComponent>(out var salt, factory))
            {
                sim.Chaos.Add(ChaosFrom(proto, salt.MinStartingChaos, salt.MaxStartingChaos, salt.LivingChaosChange,
                    salt.DeadChaosChange, salt.ChaosChangeVariationMin, salt.ChaosChangeVariationMax,
                    salt.ChaosChangeVariationExponent, salt.ChaosOffset, salt.ChaosExponent, salt.ChaosMatching,
                    salt.ChaosThreshold, salt.SpeedRamping, salt.NoRoundstartAntags, salt.IgnoreTimings,
                    salt.IgnoreIncompatible, salt.DisallowedEvents.Select(e => e.Id), salt.EventIntervalMin,
                    salt.EventIntervalMax, salt.PrimaryAntagsWeightTable, salt.RoundStartAntagsWeightTable,
                    salt.PrimaryAntagChaosBias, salt: true, factory));
            }
            else if (proto.TryComp<AntagDraftComponent>(out var draft, factory))
            {
                sim.Drafts.Add(draft);
            }
            else if (proto.TryComp<GameDirectorComponent>(out var director, factory))
            {
                sim.Directors.Add(DirectorFrom(proto, director, factory));
            }
            else if (proto.TryComp<SubGamemodesComponent>(out var sub, factory))
            {
                sim.SubGamemodes.Add((proto.ID, sub.Rules.ToList()));
            }
            else if (proto.TryComp<BasicStationEventSchedulerComponent>(out var basic, factory))
            {
                sim.Basic.Add(new SimBasicScheduler
                {
                    Id = proto.ID,
                    MinimumTimeUntilFirstEvent = basic.MinimumTimeUntilFirstEvent,
                    MinTiming = basic.MinMaxEventTiming.Min,
                    MaxTiming = basic.MinMaxEventTiming.Max,
                    Table = basic.ScheduledGameRules,
                });
            }
            else
            {
                sim.Unsimulated.Add(proto.ID);
            }
        }

        return sim;
    }

    private static SimDirector DirectorFrom(EntityPrototype proto, GameDirectorComponent d, IComponentFactory factory)
    {
        var sim = new SimDirector
        {
            Id = proto.ID,
            Stories = d.Stories.ToDictionary(p => p.Key.Id, p => p.Value),
            FallbackBeat = d.FallbackBeatName.Id,
            PendingDuration = d.PendingDuration.TotalSeconds,
            RepeatWindow = d.RepeatWindow.TotalSeconds,
            RepeatFactor = d.RepeatFactor,
            MaxDestructionBudget = d.MaxDestructionBudget,
            DestructionRegenPerMinute = d.DestructionRegenPerMinute,
            ReferencePlayers = d.ReferencePlayers,
            MinPopulationScale = d.MinPopulationScale,
            MaxPopulationScale = d.MaxPopulationScale,
            PopulationScaledMetrics = d.PopulationScaledMetrics.ToHashSet(),
            DenouementBeat = d.DenouementBeat?.Id,
            Responders = d.Responders.ToDictionary(p => p.Key, p => p.Value.Id),
            MinResponders = d.MinResponders,
            ReinforcementCooldown = d.ReinforcementCooldown.TotalSeconds,
            NoEventRetryDelay = d.NoEventRetryDelay.TotalSeconds,
            ThreatTable = d.ThreatTable.Id,
            HelpCooldown = d.HelpCooldown.TotalSeconds,
            ThreatPerPlayer = d.ThreatPerPlayer,
            StoryThreat = d.StoryThreat.ToDictionary(p => p.Key.Id, p => p.Value),
            RoundstartThreatScale = d.RoundstartThreatScale,
            MinRoundstartThreat = d.MinRoundstartThreat,
            MinReadyShare = d.MinReadyShare,
            MaxRoundstartAntagShare = d.MaxRoundstartAntagShare,
            RoundstartFallback = d.RoundstartFallback.Id,
            MidroundFallback = d.MidroundFallback.Id,
            MidroundEarliestStart = d.MidroundEarliestStart.TotalSeconds,
            MaxThreatPerPurchase = d.MaxThreatPerPurchase,
            BaseThreatCap = d.BaseThreatCap,
            ThreatCapPerSecurity = d.ThreatCapPerSecurity,
            MinThreatPurchase = d.MinThreatPurchase,
            PendingThreatTime = d.PendingThreatTime.TotalSeconds,
            RoundstartPendingTime = d.RoundstartPendingTime.TotalSeconds,
            CountStretch = d.CountStretch,
            OutOfRangePenalty = d.OutOfRangePenalty,
            OvershootPenalty = d.OvershootPenalty,
            SettleTime = d.SettleTime.TotalSeconds,
            EffectDelay = d.EffectDelay.TotalSeconds,
            RelaxStrain = d.RelaxStrain,
            RelaxTime = d.RelaxTime.TotalSeconds,
            SpotlightWindow = d.SpotlightWindow.TotalSeconds,
            SpotlightBonus = d.SpotlightBonus,
            LowPopPlayers = d.LowPopPlayers,
            MaxLowPopDelayScale = d.MaxLowPopDelayScale,
            ArmedResponseThreshold = d.ArmedResponseThreshold,
            ArmedResponseDelay = d.ArmedResponseDelay.TotalSeconds,
            ArmedResponseCooldown = d.ArmedResponseCooldown.TotalSeconds,
            MaxArmedResponses = d.MaxArmedResponses,
            ArmedResponseGhosts = d.ArmedResponseGhosts,
            SpawnerLifetime = d.SpawnerLifetime.TotalSeconds,
            MetricScales = new Dictionary<ChaosMetric, float>(d.MetricScales),
            RelaxMetrics = d.RelaxMetrics.ToHashSet(),
            SpotlightDepartments = d.SpotlightDepartments.ToDictionary(p => p.Key, p => p.Value.Id),
            ArmedResponses = d.ArmedResponses.Select(p => p.Id).ToList(),
        };

        if (proto.TryComp<SelectedGameRulesComponent>(out var selected, factory))
            sim.Table = selected.ScheduledGameRules;

        return sim;
    }

    private static SimChaosScheduler ChaosFrom(EntityPrototype proto, float minStart, float maxStart, float living,
        float dead, float varMin, float varMax, float varExp, float offset, float exponent, float matching,
        float threshold, float ramping, bool noRoundstart, bool ignoreTimings, bool ignoreIncompatible,
        IEnumerable<string> disallowed, TimeSpan intervalMin, TimeSpan intervalMax, string primary, string roundstart,
        float primaryBias, bool salt, IComponentFactory factory)
    {
        var sim = new SimChaosScheduler
        {
            Id = proto.ID,
            Salt = salt,
            MinStartingChaos = minStart,
            MaxStartingChaos = maxStart,
            LivingChaosChange = living,
            DeadChaosChange = dead,
            ChaosChangeVariationMin = varMin,
            ChaosChangeVariationMax = varMax,
            ChaosChangeVariationExponent = varExp,
            ChaosOffset = offset,
            ChaosExponent = exponent,
            ChaosMatching = matching,
            ChaosThreshold = threshold,
            SpeedRamping = ramping,
            NoRoundstartAntags = noRoundstart,
            IgnoreTimings = ignoreTimings,
            IgnoreIncompatible = ignoreIncompatible,
            DisallowedEvents = disallowed.ToHashSet(),
            EventIntervalMin = intervalMin.TotalSeconds,
            EventIntervalMax = intervalMax.TotalSeconds,
            PrimaryTable = primary,
            RoundstartTable = roundstart,
            PrimaryAntagChaosBias = primaryBias,
            // SecretTP hooks are raised only for this exact rule id.
            TpHooks = !salt && proto.ID == Content.Shared.GameTicking.SecretTPConstants.RuleId,
        };

        if (proto.TryComp<SelectedGameRulesComponent>(out var selected, factory))
            sim.Table = selected.ScheduledGameRules;

        if (proto.TryComp<SecretTPComponent>(out var tp, factory))
        {
            sim.Tp = new SimTpBudget
            {
                JobPoints = tp.JobPoints.ToDictionary(p => p.Key.Id, p => p.Value),
                AntagPoints = tp.AntagPoints.ToDictionary(p => p.Key.Id, p => p.Value),
                RuleBlacklist = tp.RuleBlacklist.Select(r => r.Id).ToHashSet(),
                RuleMinimumAliveDepartments = tp.RuleMinimumAliveDepartments.ToDictionary(
                    p => p.Key.Id,
                    p => p.Value?.ToDictionary(d => d.Key.Id, d => d.Value) ?? new Dictionary<string, int>()),
                GreenShiftWeight = tp.GreenShiftWeight,
                RedShiftWeight = tp.RedShiftWeight,
                DeathReleaseSeconds = tp.DeathReleaseSeconds,
            };
        }

        return sim;
    }

    private static SimRule ExtractRule(EntityPrototype proto, GameRuleComponent gameRule, IPrototypeManager protos, IComponentFactory factory)
    {
        var rule = new SimRule
        {
            Id = proto.ID,
            RuleChaosScore = gameRule.ChaosScore,
            MinPlayers = gameRule.MinPlayers,
            DelayMin = gameRule.Delay?.Min,
            DelayMax = gameRule.Delay?.Max,
        };

        if (proto.TryComp<TagComponent>(out var tags, factory))
            rule.LoneRun = tags.Tags.Any(t => t.Id == "LoneRunRule");

        rule.MalfAi = proto.Components.ContainsKey("MalfAiRule");

        if (proto.TryComp<PendingPirateRuleComponent>(out var pirates, factory))
            rule.SpawnsRule = pirates.PirateSpawnRule.Id;

        if (proto.TryComp<StationEventComponent>(out var ev, factory))
        {
            rule.Event = new SimStationEvent
            {
                Weight = ev.Weight,
                EarliestStart = ev.EarliestStart,
                ReoccurrenceDelay = ev.ReoccurrenceDelay,
                Duration = ev.Duration?.TotalSeconds,
                MaxDuration = ev.MaxDuration?.TotalSeconds,
                MinimumPlayers = ev.MinimumPlayers,
                MaxOccurrences = ev.MaxOccurrences,
                OccursDuringRoundEnd = ev.OccursDuringRoundEnd,
                IsSelectable = ev.IsSelectable,
                EventType = ev.EventType.Id,
                Chaos = new ChaosMetrics(ev.Chaos),
                Destruction = ev.Destruction,
            };
        }

        if (proto.TryComp<GameDirectorReinforcementComponent>(out var reinforcement, factory))
        {
            rule.Reinforcement = new SimReinforcement
            {
                Departments = reinforcement.Departments.Select(dep => dep.Id).ToHashSet(),
                UnderstaffedBelow = reinforcement.UnderstaffedBelow,
                RequiredGhosts = reinforcement.RequiredGhosts,
            };
        }

        if (proto.TryComp<GameDirectorRequiresStaffComponent>(out var requiresStaff, factory))
            rule.RequiresStaff = requiresStaff.Departments.Select(dep => dep.Id).ToHashSet();

        if (proto.TryComp<GlimmerEventComponent>(out var glimmer, factory))
        {
            rule.Glimmer = new SimGlimmerBand
            {
                Minimum = glimmer.MinimumGlimmer,
                Maximum = glimmer.MaximumGlimmer,
                BurnLower = glimmer.GlimmerBurnLower,
                BurnUpper = glimmer.GlimmerBurnUpper,
            };
        }

        if (proto.TryComp<AntagSelectionComponent>(out var selection, factory))
        {
            rule.SelectionPrePlayerSpawn = selection.SelectionTime == AntagSelectionTime.PrePlayerSpawn;
            rule.Antags = new List<SimAntagDef>();
            foreach (var def in selection.Definitions)
            {
                var first = def.PrefRoles.FirstOrDefault().Id;
                if (string.IsNullOrEmpty(first))
                    first = def.FallbackRoles.FirstOrDefault().Id;

                var mindRoleAntags = new List<string>();
                foreach (var mindRole in def.MindRoles ?? new())
                {
                    if (protos.TryIndex<EntityPrototype>(mindRole, out var mindProto)
                        && mindProto.TryComp<MindRoleComponent>(out var role, factory)
                        && role.AntagPrototype is { } antag)
                    {
                        mindRoleAntags.Add(antag.Id);
                    }
                }

                rule.Antags.Add(new SimAntagDef
                {
                    Min = def.Min,
                    Max = def.Max,
                    MinRange = def.MinRange is { } minRange ? (minRange.Min, minRange.Max) : null,
                    MaxRange = def.MaxRange is { } maxRange ? (maxRange.Min, maxRange.Max) : null,
                    PlayerRatio = def.PlayerRatio,
                    ChaosScore = def.ChaosScore,
                    PickPlayer = def.PickPlayer,
                    HasSpawner = def.SpawnerPrototype != null,
                    FirstRole = string.IsNullOrEmpty(first) ? null : first,
                    MindRoleAntags = mindRoleAntags,
                    Label = !string.IsNullOrEmpty(first) ? first : mindRoleAntags.FirstOrDefault() ?? proto.ID,
                });
            }
        }

        return rule;
    }
}

public sealed class SimPreset
{
    public string Id = "";
    public readonly List<SimChaosScheduler> Chaos = new();
    public readonly List<SimBasicScheduler> Basic = new();
    public readonly List<AntagDraftComponent> Drafts = new();
    public readonly List<SimDirector> Directors = new();
    public readonly List<(string Id, List<EntitySpawnEntry> Rules)> SubGamemodes = new();
    public readonly List<string> Unsimulated = new();
}

public sealed class SimRule
{
    public string Id = "";
    public float? RuleChaosScore;
    public int MinPlayers;
    public int? DelayMin;
    public int? DelayMax;
    public bool LoneRun;

    public bool MalfAi;
    public bool SelectionPrePlayerSpawn;

    public SimStationEvent? Event;
    public SimGlimmerBand? Glimmer;

    public SimReinforcement? Reinforcement;

    public HashSet<string> RequiresStaff = new();

    public List<SimAntagDef>? Antags;

    public string? SpawnsRule;
}

public sealed class SimStationEvent
{
    public float Weight;
    public int EarliestStart;
    public int ReoccurrenceDelay;
    public double? Duration;
    public double? MaxDuration;
    public int MinimumPlayers;
    public int? MaxOccurrences;
    public bool OccursDuringRoundEnd;
    public bool IsSelectable;
    public string EventType = "";

    public ChaosMetrics Chaos = new();

    public int Destruction;
}

public sealed class SimReinforcement
{
    public HashSet<string> Departments = new();
    public int UnderstaffedBelow;
    public int RequiredGhosts;
}

public sealed class SimDirector
{
    public string Id = "";
    public EntityTableSelector? Table;
    public Dictionary<string, float> Stories = new();
    public string FallbackBeat = "";
    public double PendingDuration;
    public double RepeatWindow;
    public float RepeatFactor;
    public float MaxDestructionBudget;
    public float DestructionRegenPerMinute;
    public int ReferencePlayers;
    public float MinPopulationScale;
    public float MaxPopulationScale;
    public HashSet<ChaosMetric> PopulationScaledMetrics = new();
    public string? DenouementBeat;
    public Dictionary<ChaosMetric, string> Responders = new();
    public int MinResponders;
    public double ReinforcementCooldown;
    public double NoEventRetryDelay;
    public string ThreatTable = "";
    public double HelpCooldown;
    public float ThreatPerPlayer;
    public Dictionary<string, float> StoryThreat = new();
    public float RoundstartThreatScale;
    public float MinRoundstartThreat;
    public float MinReadyShare;
    public float MaxRoundstartAntagShare;
    public string RoundstartFallback = "";
    public string MidroundFallback = "";
    public double MidroundEarliestStart;
    public float MaxThreatPerPurchase;
    public float BaseThreatCap;
    public float ThreatCapPerSecurity;
    public float MinThreatPurchase;
    public double PendingThreatTime;
    public double RoundstartPendingTime;
    public float CountStretch;
    public float OutOfRangePenalty;
    public float OvershootPenalty;
    public double SettleTime;
    public double EffectDelay;
    public float RelaxStrain;
    public double RelaxTime;
    public double SpotlightWindow;
    public float SpotlightBonus;
    public int LowPopPlayers;
    public float MaxLowPopDelayScale;
    public float ArmedResponseThreshold;
    public double ArmedResponseDelay;
    public double ArmedResponseCooldown;
    public int MaxArmedResponses;
    public int ArmedResponseGhosts;
    public double SpawnerLifetime;
    public Dictionary<ChaosMetric, float> MetricScales = new();
    public HashSet<ChaosMetric> RelaxMetrics = new();
    public Dictionary<ChaosMetric, string> SpotlightDepartments = new();
    public List<string> ArmedResponses = new();
}

public sealed class SimGlimmerBand
{
    public int Minimum;
    public int Maximum;
    public int BurnLower;
    public int BurnUpper;
}

public sealed class SimAntagDef
{
    public int Min;
    public int Max;
    public (int Min, int Max)? MinRange;
    public (int Min, int Max)? MaxRange;
    public int PlayerRatio;
    public float? ChaosScore;
    public bool PickPlayer;
    public bool HasSpawner;

    // True when this is a synthesized ghost-role rule.
    public bool Synthetic;

    public string? FirstRole;
    public List<string> MindRoleAntags = new();
    public string Label = "";
}

public sealed class SimChaosScheduler
{
    public string Id = "";
    public bool Salt;
    public bool TpHooks;
    public SimTpBudget? Tp;
    public EntityTableSelector? Table;
    public float MinStartingChaos;
    public float MaxStartingChaos;
    public float LivingChaosChange;
    public float DeadChaosChange;
    public float ChaosChangeVariationMin;
    public float ChaosChangeVariationMax;
    public float ChaosChangeVariationExponent;
    public float ChaosOffset;
    public float ChaosExponent;
    public float ChaosMatching;
    public float ChaosThreshold;
    public float SpeedRamping;
    public bool NoRoundstartAntags;
    public bool IgnoreTimings;
    public bool IgnoreIncompatible;
    public HashSet<string> DisallowedEvents = new();
    public double EventIntervalMin;
    public double EventIntervalMax;
    public string PrimaryTable = "";
    public string RoundstartTable = "";
    public float PrimaryAntagChaosBias;
}

public sealed class SimTpBudget
{
    public Dictionary<string, int> JobPoints = new();
    public Dictionary<string, int> AntagPoints = new();
    public HashSet<string> RuleBlacklist = new();
    public Dictionary<string, Dictionary<string, int>> RuleMinimumAliveDepartments = new();
    public float GreenShiftWeight;
    public float RedShiftWeight;
    public float DeathReleaseSeconds;
}

public sealed class SimBasicScheduler
{
    public string Id = "";
    public float MinimumTimeUntilFirstEvent;
    public int MinTiming;
    public int MaxTiming;
    public EntityTableSelector Table = default!;
}
