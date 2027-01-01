// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Shitmed.Medical.Trauma;
using Content.Shared.EntityEffects.Effects;
using Content.Shared.Body.Components;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reaction;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Forensics;
using Content.Shared.Forensics.Components;
using Content.Shared.GameTicking;
using Robust.Shared.Timing;

namespace Content.Server.Body.Systems;

public sealed class BloodstreamSystem : SharedBloodstreamSystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MetabolizerSystem _metabolizer = default!;

    private EntityQuery<BloodstreamComponent> _bloodstreamQuery;
    private readonly List<EntityUid> _pendingStagger = new();

    // Pirate: healing and a new bleed can both occur between two trauma ticks.
    protected override void BeforeBleedIncrease(EntityUid uid, float remaining)
    {
        if (TryComp<ConstantBleedComponent>(uid, out var bleed))
            bleed.Amount = MathF.Min(bleed.Amount, remaining);
    }

    public override void Initialize()
    {
        base.Initialize();

        _bloodstreamQuery = GetEntityQuery<BloodstreamComponent>();

        SubscribeLocalEvent<BloodstreamComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<BloodstreamComponent, GenerateDnaEvent>(OnDnaGenerated);
        SubscribeLocalEvent<RoundRestartCleanupEvent>(OnRoundRestartCleanup);
    }

    private void OnRoundRestartCleanup(RoundRestartCleanupEvent ev)
    {
        _pendingStagger.Clear();
    }

    public override void Update(float frameTime)
    {
        if (_pendingStagger.Count > 0)
        {
            var curTime = _timing.CurTime;
            for (var i = _pendingStagger.Count - 1; i >= 0; i--)
            {
                var uid = _pendingStagger[i];
                if (!_bloodstreamQuery.TryComp(uid, out var comp) || Deleted(uid))
                {
                    _pendingStagger.RemoveAt(i);
                    continue;
                }

                if (MetaData(uid).EntityLifeStage < EntityLifeStage.MapInitialized)
                    continue;

                if (comp.NextUpdate > curTime)
                {
                    var interval = comp.AdjustedUpdateInterval;
                    var offset = _metabolizer.GetBodyPhaseOffset(uid, interval, maxWindow: interval);
                    if (offset > TimeSpan.Zero && comp.NextUpdate - offset > curTime)
                    {
                        comp.NextUpdate -= offset;
                        DirtyField(uid, comp, nameof(BloodstreamComponent.NextUpdate));
                    }
                }

                _pendingStagger.RemoveAt(i);
            }
        }

        base.Update(frameTime);
    }

    // not sure if we can move this to shared or not
    // it would certainly help if SolutionContainer was documented
    // but since we usually don't add the component dynamically to entities we can keep this unpredicted for now
    private void OnComponentInit(Entity<BloodstreamComponent> entity, ref ComponentInit args)
    {
        if (!SolutionContainer.EnsureSolution(entity.Owner,
                entity.Comp.BloodSolutionName,
                out var bloodSolution) ||
            !SolutionContainer.EnsureSolution(entity.Owner,
                entity.Comp.BloodTemporarySolutionName,
                out var tempSolution))
            return;

        bloodSolution.MaxVolume = entity.Comp.BloodReferenceSolution.Volume * entity.Comp.MaxVolumeModifier;
        tempSolution.MaxVolume = entity.Comp.BleedPuddleThreshold * 4; // give some leeway, for chemstream as well
        entity.Comp.BloodReferenceSolution.SetReagentData(GetEntityBloodData((entity, entity.Comp)));

        // Fill blood solution with BLOOD
        // The DNA string might not be initialized yet, but the reagent data gets updated in the GenerateDnaEvent subscription
        var solution = entity.Comp.BloodReferenceSolution.Clone();
        solution.ScaleTo(entity.Comp.BloodReferenceSolution.Volume - bloodSolution.Volume);
        bloodSolution.AddSolution(solution, PrototypeManager);
        _pendingStagger.Add(entity.Owner);
    }

    // forensics is not predicted yet
    private void OnDnaGenerated(Entity<BloodstreamComponent> entity, ref GenerateDnaEvent args)
    {
        if (SolutionContainer.ResolveSolution(entity.Owner, entity.Comp.BloodSolutionName, ref entity.Comp.BloodSolution, out var bloodSolution))
        {
            var data = NewEntityBloodData(entity);
            entity.Comp.BloodReferenceSolution.SetReagentData(data);

            foreach (var reagent in bloodSolution.Contents)
            {
                List<ReagentData> reagentData = reagent.Reagent.EnsureReagentData();
                reagentData.RemoveAll(x => x is DnaData);
                reagentData.AddRange(data);
            }
        }
        else
            Log.Error("Unable to set bloodstream DNA, solution entity could not be resolved");
    }

    /// <summary>
    /// Get the reagent data for blood that a specific entity should have.
    /// </summary>
    public List<ReagentData> GetEntityBloodData(EntityUid uid)
    {
        var bloodData = new List<ReagentData>();
        var dnaData = new DnaData();

        if (TryComp<DnaComponent>(uid, out var donorComp))
        {
            if (donorComp.DNA != null)
                dnaData.DNA = donorComp.DNA;
            else
                dnaData.DNA = Loc.GetString("forensics-dna-unknown");
        }
        else
            dnaData.DNA = Loc.GetString("forensics-dna-unknown");

        bloodData.Add(dnaData);

        return bloodData;
    }
}
