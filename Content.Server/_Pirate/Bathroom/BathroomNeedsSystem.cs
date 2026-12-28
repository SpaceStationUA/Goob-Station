// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Pirate.Bathroom;
using Content.Shared.Alert;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Chemistry.Reagent;
using Content.Shared.Drunk;
using Content.Shared.Electrocution;
using Content.Shared.Explosion;
using Content.Shared.Mobs.Systems;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.EntitySystems;
using Content.Shared.Popups;
using Content.Shared.Rejuvenate;
using Content.Shared.StatusEffectNew;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bathroom;

/// <summary>
/// Fills bladders and bowels, warns about them and causes accidents.
/// </summary>
public sealed partial class BathroomNeedsSystem : SharedBathroomNeedsSystem
{
    [Dependency] private AlertsSystem _alerts = default!;
    [Dependency] private IngestionSystem _ingestion = default!;
    [Dependency] private MobStateSystem _mobState = default!;
    [Dependency] private IPrototypeManager _proto = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private StatusEffectsSystem _status = default!;
    [Dependency] private IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BathroomNeedsComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<BathroomNeedsComponent, RejuvenateEvent>(OnRejuvenate);
        SubscribeLocalEvent<BathroomNeedsComponent, IngestingEvent>(OnIngesting);
        SubscribeLocalEvent<BathroomNeedsComponent, ElectrocutedEvent>(OnElectrocuted);
        SubscribeLocalEvent<BathroomNeedsComponent, BeforeExplodeEvent>(OnExplode);

        InitializeRelief();
        InitializeToilet();
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var now = _timing.CurTime;

        // Only mobs with a player: nobody would take the others to the toilet.
        var query = EntityQueryEnumerator<BathroomNeedsComponent, ActorComponent>();
        while (query.MoveNext(out var uid, out var needs, out _))
        {
            if (now < needs.NextUpdate)
                continue;

            needs.NextUpdate = now + needs.UpdateInterval;
            UpdateNeeds((uid, needs), now);
        }

        UpdateSmell(now);
    }

    private void UpdateNeeds(Entity<BathroomNeedsComponent> ent, TimeSpan now)
    {
        var needs = ent.Comp;
        if (needs.Relieved && now >= needs.ReliefEnd)
            SetRelieved(ent, false);

        var alive = _mobState.IsAlive(ent);
        if (alive && (HasNeed(ent, BathroomNeed.Bladder) || HasNeed(ent, BathroomNeed.Bowel)))
            _alerts.ShowAlert(ent.Owner, needs.Alert);
        else
            _alerts.ClearAlert(ent.Owner, needs.Alert);

        if (!alive)
            return;

        RecordTraces(ent);

        var seconds = (float) needs.UpdateInterval.TotalSeconds;
        if (HasNeed(ent, BathroomNeed.Bladder))
        {
            var digested = Digest(ref needs.PendingBladder, needs.DigestionRate * seconds);
            SetNeed(ent.AsNullable(), BathroomNeed.Bladder, needs.Bladder + needs.BladderRate * needs.BladderMultiplier * seconds + digested);
        }

        if (HasNeed(ent, BathroomNeed.Bowel))
        {
            var digested = Digest(ref needs.PendingBowel, needs.DigestionRate * seconds);
            SetNeed(ent.AsNullable(), BathroomNeed.Bowel, needs.Bowel + needs.BowelRate * needs.BowelMultiplier * seconds + digested);
        }

        if (needs.Frightened)
        {
            needs.Frightened = false;
            HaveAccident(ent, BathroomNeed.Bladder, "bathroom-fright");
        }

        // Whoever is already busy on the toilet has made it in time.
        if (!DoAfter.IsRunning(needs.DoAfter))
        {
            if (needs.Bladder >= BathroomNeedsComponent.Max)
                HaveAccident(ent, BathroomNeed.Bladder);

            if (needs.Bowel >= BathroomNeedsComponent.Max)
                HaveAccident(ent, BathroomNeed.Bowel);

            UpdateDrunk(ent, now);
        }

        if (IsStrong(needs) && now >= needs.NextRumble)
            Rumble(ent, needs.Bowel >= needs.StrongThreshold ? BathroomNeed.Bowel : BathroomNeed.Bladder);
    }

    private void UpdateDrunk(Entity<BathroomNeedsComponent> ent, TimeSpan now)
    {
        // The first check comes a full interval after getting this drunk.
        if (!IsVeryDrunk(ent, now))
        {
            ent.Comp.NextDrunkCheck = now + ent.Comp.DrunkInterval;
            return;
        }

        if (now < ent.Comp.NextDrunkCheck)
            return;

        ent.Comp.NextDrunkCheck = now + ent.Comp.DrunkInterval;

        var bladder = ent.Comp.Bladder >= ent.Comp.MinToRelieve;
        var bowel = ent.Comp.Bowel >= ent.Comp.MinToRelieve;
        if (!bladder && !bowel || !_random.Prob(ent.Comp.DrunkChance))
            return;

        var need = bladder && (!bowel || _random.Prob(0.5f)) ? BathroomNeed.Bladder : BathroomNeed.Bowel;
        HaveAccident(ent, need, $"bathroom-drunk-{Key(need)}");
    }

    private bool IsVeryDrunk(Entity<BathroomNeedsComponent> ent, TimeSpan now)
    {
        return _status.HasStatusEffect(ent, SharedDrunkSystem.Drunk)
            && _status.TryGetTime(ent, SharedDrunkSystem.Drunk, out var time)
            && (time.EndEffectTime is not { } end || end - now >= ent.Comp.DrunkThreshold);
    }

    private static float Digest(ref float pending, float rate)
    {
        var amount = MathF.Min(pending, rate);
        pending -= amount;
        return amount;
    }

    protected override void OnNeedChanged(Entity<BathroomNeedsComponent> ent, BathroomNeed need, float old, float value)
    {
        if (old < ent.Comp.StrongThreshold && value >= ent.Comp.StrongThreshold)
            Rumble(ent, need);
        else if (old < ent.Comp.UrgeThreshold && value >= ent.Comp.UrgeThreshold)
            Popup.PopupEntity(Loc.GetString($"bathroom-urge-{Key(need)}"), ent, ent);
    }

    private void Rumble(Entity<BathroomNeedsComponent> ent, BathroomNeed need)
    {
        ent.Comp.NextRumble = _timing.CurTime + ent.Comp.RumbleInterval;
        Popup.PopupEntity(Loc.GetString($"bathroom-strong-{Key(need)}"), ent, ent, PopupType.MediumCaution);
        if (need == BathroomNeed.Bowel)
            Audio.PlayPvs(ent.Comp.RumbleSound, ent);
    }

    private static string Key(BathroomNeed need) => need == BathroomNeed.Bladder ? "bladder" : "bowel";

    private void SetRelieved(Entity<BathroomNeedsComponent> ent, bool relieved)
    {
        ent.Comp.Relieved = relieved;
        ent.Comp.ReliefEnd = _timing.CurTime + ent.Comp.ReliefDuration;
        Dirty(ent);
        Movement.RefreshMovementSpeedModifiers(ent);
    }

    private void OnShutdown(Entity<BathroomNeedsComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent))
            _alerts.ClearAlert(ent.Owner, ent.Comp.Alert);
    }

    private void OnRejuvenate(Entity<BathroomNeedsComponent> ent, ref RejuvenateEvent args)
    {
        ent.Comp.PendingBladder = 0;
        ent.Comp.PendingBowel = 0;
        ent.Comp.Frightened = false;
        ent.Comp.Traces.Clear();
        SetNeed(ent.AsNullable(), BathroomNeed.Bladder, 0);
        SetNeed(ent.AsNullable(), BathroomNeed.Bowel, 0);
    }

    private void OnIngesting(Entity<BathroomNeedsComponent> ent, ref IngestingEvent args)
    {
        var amount = args.Split.Volume.Float();
        if (_ingestion.GetEdibleType(args.Food) == IngestionSystem.Drink)
            ent.Comp.PendingBladder += amount * ent.Comp.BladderPerUnit * ent.Comp.BladderMultiplier;
        else
            ent.Comp.PendingBowel += amount * ent.Comp.BowelPerUnit * ent.Comp.BowelMultiplier;
    }

    private void OnElectrocuted(Entity<BathroomNeedsComponent> ent, ref ElectrocutedEvent args)
    {
        TryFrighten(ent, args.ShockDamage ?? 0);
    }

    private void OnExplode(Entity<BathroomNeedsComponent> ent, ref BeforeExplodeEvent args)
    {
        TryFrighten(ent, args.Damage.GetTotal().Float());
    }

    private void TryFrighten(Entity<BathroomNeedsComponent> ent, float damage)
    {
        if (damage < ent.Comp.FrightDamage
            || ent.Comp.Bladder < ent.Comp.FrightMinBladder
            || !HasComp<ActorComponent>(ent)
            || !_random.Prob(ent.Comp.FrightChance))
            return;

        // The explosion is still being processed, so the puddle has to wait for the next update.
        ent.Comp.Frightened = true;
        ent.Comp.NextUpdate = _timing.CurTime;
    }

    /// <summary>
    /// Remembers which substances were in the blood, so that urine still shows them after they are gone.
    /// </summary>
    private void RecordTraces(Entity<BathroomNeedsComponent> ent)
    {
        if (ent.Comp.Traces.Count >= ent.Comp.MaxTraces
            || !TryComp<BloodstreamComponent>(ent, out var blood)
            || !_solutions.TryGetSolution(ent.Owner, blood.BloodSolutionName, out _, out var solution))
            return;

        foreach (var (reagent, _) in solution.Contents)
        {
            if (ent.Comp.Traces.Count < ent.Comp.MaxTraces
                && !ent.Comp.Traces.Contains(reagent.Prototype)
                && blood.BloodReferenceSolution.Contents.All(r => r.Reagent.Prototype != reagent.Prototype)
                && _proto.TryIndex<ReagentPrototype>(reagent.Prototype, out var proto)
                && !ent.Comp.IgnoredTraceGroups.Contains(proto.Group))
                ent.Comp.Traces.Add(reagent.Prototype);
        }
    }
}
