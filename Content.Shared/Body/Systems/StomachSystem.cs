// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Body.Components;
using Content.Shared.Body.Events;
using Content.Shared.Body.Organ;
using Content.Shared.Chemistry.Components;
using Content.Shared.Chemistry.Components.SolutionManager;
using Robust.Shared.Containers;
using Robust.Shared.GameObjects;
using Robust.Shared.Timing;

namespace Content.Shared.Body.Systems
{
    public sealed class StomachSystem : EntitySystem
    {
        [Dependency] private readonly IGameTiming _gameTiming = default!;
        [Dependency] private readonly SharedSolutionContainerSystem _solutionContainerSystem = default!;

        public const string DefaultSolutionName = "stomach";

        private readonly HashSet<EntityUid> _activeStomachs = new();
        private readonly List<EntityUid> _stomachRemovals = new();
        private readonly List<EntityUid> _pendingStomachAdds = new();
        private readonly List<StomachComponent.ReagentDelta> _expiredDeltas = new();
        private readonly Solution _transferSolution = new();
        private EntityQuery<StomachComponent> _stomachQuery;
        private EntityQuery<OrganComponent> _organQuery;
        private EntityQuery<SolutionContainerManagerComponent> _solutionManagerQuery;
        private EntityQuery<MetaDataComponent> _metaQuery;
        private bool _updatingStomachs;

        public override void Initialize()
        {
            _stomachQuery = GetEntityQuery<StomachComponent>();
            _organQuery = GetEntityQuery<OrganComponent>();
            _solutionManagerQuery = GetEntityQuery<SolutionContainerManagerComponent>();
            _metaQuery = GetEntityQuery<MetaDataComponent>();

            SubscribeLocalEvent<StomachComponent, MapInitEvent>(OnMapInit);
            SubscribeLocalEvent<StomachComponent, ComponentStartup>(OnStomachStartup);
            SubscribeLocalEvent<StomachComponent, ComponentRemove>(OnStomachRemove);
            SubscribeLocalEvent<StomachComponent, EntityUnpausedEvent>(OnUnpaused);
            SubscribeLocalEvent<StomachComponent, EntRemovedFromContainerMessage>(OnEntRemoved);
            SubscribeLocalEvent<StomachComponent, ApplyMetabolicMultiplierEvent>(OnApplyMetabolicMultiplier);
        }

        public override void Shutdown()
        {
            base.Shutdown();
            _activeStomachs.Clear();
            _stomachRemovals.Clear();
            _pendingStomachAdds.Clear();
            _expiredDeltas.Clear();
            _updatingStomachs = false;
        }

        private void OnMapInit(Entity<StomachComponent> ent, ref MapInitEvent args)
        {
            ent.Comp.NextUpdate = _gameTiming.CurTime + ent.Comp.AdjustedUpdateInterval;
            TrackStomach(ent.Owner, ent.Comp);
        }

        private void OnStomachStartup(Entity<StomachComponent> ent, ref ComponentStartup args)
        {
            TrackStomach(ent.Owner, ent.Comp);
        }

        private void OnStomachRemove(Entity<StomachComponent> ent, ref ComponentRemove args)
        {
            if (_updatingStomachs)
                _stomachRemovals.Add(ent.Owner);
            else
                _activeStomachs.Remove(ent.Owner);
        }

        private void TrackStomach(EntityUid uid, StomachComponent stomach)
        {
            if (stomach.ReagentDeltas.Count == 0)
            {
                if (!_updatingStomachs)
                    _activeStomachs.Remove(uid);
                return;
            }

            if (_updatingStomachs)
                _pendingStomachAdds.Add(uid);
            else
                _activeStomachs.Add(uid);
        }

        private void OnUnpaused(Entity<StomachComponent> ent, ref EntityUnpausedEvent args)
        {
            ent.Comp.NextUpdate += args.PausedTime;
        }

        private void OnEntRemoved(Entity<StomachComponent> ent, ref EntRemovedFromContainerMessage args)
        {
            // Make sure the removed entity was our contained solution
            if (ent.Comp.Solution is not { } solution || args.Entity != solution.Owner)
                return;

            // Cleared our cached reference to the solution entity
            ent.Comp.Solution = null;
        }

        public override void Update(float frameTime)
        {
            base.Update(frameTime);

            if (_activeStomachs.Count == 0)
                return;

            var curTime = _gameTiming.CurTime;
            _updatingStomachs = true;

            try
            {
                _stomachRemovals.Clear();

                foreach (var uid in _activeStomachs)
                {
                    if (!_metaQuery.TryComp(uid, out var meta) || meta.EntityPaused)
                        continue;

                    if (!_stomachQuery.TryComp(uid, out var stomach) ||
                        !_organQuery.TryComp(uid, out var organ) ||
                        !_solutionManagerQuery.TryComp(uid, out var sol))
                    {
                        _stomachRemovals.Add(uid);
                        continue;
                    }

                    if (curTime < stomach.NextUpdate)
                        continue;

                    stomach.NextUpdate += stomach.AdjustedUpdateInterval;

                    // Get our solutions
                    if (!_solutionContainerSystem.ResolveSolution((uid, sol), DefaultSolutionName, ref stomach.Solution, out var stomachSolution))
                        continue;

                    if (organ.Body is not { } body || !_solutionContainerSystem.TryGetSolution(body, stomach.BodySolutionName, out var bodySolution))
                        continue;

                    _expiredDeltas.Clear();
                    foreach (var delta in stomach.ReagentDeltas)
                    {
                        delta.Increment(stomach.AdjustedUpdateInterval);
                        if (delta.Lifetime > stomach.DigestionDelay)
                            _expiredDeltas.Add(delta);
                    }

                    var hasTransfer = _expiredDeltas.Count > 0;
                    if (hasTransfer)
                    {
                        _transferSolution.RemoveAllSolution();

                        foreach (var delta in _expiredDeltas)
                        {
                            if (stomachSolution.TryGetReagent(delta.ReagentQuantity.Reagent, out var reagent))
                            {
                                if (reagent.Quantity > delta.ReagentQuantity.Quantity)
                                    reagent = new(reagent.Reagent, delta.ReagentQuantity.Quantity);

                                stomachSolution.RemoveReagent(reagent);
                                _transferSolution.AddReagent(reagent);
                            }
                        }

                        foreach (var delta in _expiredDeltas)
                        {
                            stomach.ReagentDeltas.Remove(delta);
                        }
                    }

                    _solutionContainerSystem.UpdateChemicals(stomach.Solution.Value);

                    // Transfer everything to the body solution!
                    if (hasTransfer)
                        _solutionContainerSystem.TryAddSolution(bodySolution.Value, _transferSolution);

                    if (stomach.ReagentDeltas.Count == 0)
                        _stomachRemovals.Add(uid);
                }

                foreach (var uid in _stomachRemovals)
                    _activeStomachs.Remove(uid);

                _stomachRemovals.Clear();

                if (_pendingStomachAdds.Count > 0)
                {
                    foreach (var uid in _pendingStomachAdds)
                        _activeStomachs.Add(uid);

                    _pendingStomachAdds.Clear();
                }
            }
            finally
            {
                _updatingStomachs = false;
            }
        }

        private void OnApplyMetabolicMultiplier(Entity<StomachComponent> ent, ref ApplyMetabolicMultiplierEvent args)
        {
            ent.Comp.UpdateIntervalMultiplier = args.Multiplier;
        }

        public bool CanTransferSolution(
            EntityUid uid,
            Solution solution,
            StomachComponent? stomach = null,
            SolutionContainerManagerComponent? solutions = null)
        {
            return Resolve(uid, ref stomach, ref solutions, logMissing: false)
                && _solutionContainerSystem.ResolveSolution((uid, solutions), DefaultSolutionName, ref stomach.Solution, out var stomachSolution)
                // TODO: For now no partial transfers. Potentially change by design
                && stomachSolution.CanAddSolution(solution);
        }

        public bool TryTransferSolution(
            EntityUid uid,
            Solution solution,
            StomachComponent? stomach = null,
            SolutionContainerManagerComponent? solutions = null)
        {
            if (!Resolve(uid, ref stomach, ref solutions, logMissing: false)
                || !_solutionContainerSystem.ResolveSolution((uid, solutions), DefaultSolutionName, ref stomach.Solution)
                || !CanTransferSolution(uid, solution, stomach, solutions))
            {
                return false;
            }

            _solutionContainerSystem.TryAddSolution(stomach.Solution.Value, solution);
            var wasEmpty = stomach.ReagentDeltas.Count == 0;

            // Add each reagent to ReagentDeltas. Used to track how long each reagent has been in the stomach
            foreach (var reagent in solution.Contents)
            {
                stomach.ReagentDeltas.Add(new StomachComponent.ReagentDelta(reagent));
            }

            if (wasEmpty && stomach.ReagentDeltas.Count > 0)
            {
                var curTime = _gameTiming.CurTime;
                var interval = stomach.AdjustedUpdateInterval;
                if (interval <= TimeSpan.Zero || stomach.NextUpdate <= TimeSpan.Zero || stomach.NextUpdate > curTime + interval)
                {
                    stomach.NextUpdate = curTime + interval;
                }
                else if (stomach.NextUpdate <= curTime)
                {
                    var elapsedTicks = (curTime - stomach.NextUpdate).Ticks;
                    var steps = elapsedTicks / interval.Ticks + 1;
                    stomach.NextUpdate += TimeSpan.FromTicks(steps * interval.Ticks);
                }
            }

            TrackStomach(uid, stomach);

            return true;
        }
    }
}
