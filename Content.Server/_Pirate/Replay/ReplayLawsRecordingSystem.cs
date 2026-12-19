// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using System.Linq;
using Content.Server.Silicons.Laws;
using Content.Shared._Pirate.Replay;
using Content.Shared.Silicons.Laws;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Station;
using Robust.Shared.GameStates;
using Robust.Shared.Replays;

namespace Content.Server._Pirate.Replay;

/// <summary>
/// Keeps <see cref="ReplayLawsComponent"/> current while a replay is recording.
/// </summary>
/// <remarks>
/// Polled because law changes raise no event. No work is needed while recording is off.
/// </remarks>
public sealed partial class ReplayLawsRecordingSystem : EntitySystem
{
    [Dependency] private readonly IReplayRecordingManager _replay = default!;
    [Dependency] private readonly SiliconLawSystem _siliconLaws = default!;

    [Dependency] private readonly SharedStationSystem _station = default!;

    private const float UpdateInterval = 2f;

    private float _accumulator;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ReplayLawsComponent, ComponentGetStateAttemptEvent>(OnGetStateAttempt);
    }

    // Real players have a session; the replay recorder doesn't.
    private void OnGetStateAttempt(Entity<ReplayLawsComponent> ent, ref ComponentGetStateAttemptEvent args)
    {
        if (args.Player != null)
            args.Cancelled = true;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        if (!_replay.IsRecording)
        {
            _accumulator = UpdateInterval;
            return;
        }

        _accumulator += frameTime;
        if (_accumulator < UpdateInterval)
            return;

        _accumulator = 0f;

        var silicons = EntityQueryEnumerator<SiliconLawBoundComponent>();
        while (silicons.MoveNext(out var uid, out var bound))
        {
            var laws = ReadLaws(uid, bound);
            var comp = EnsureComp<ReplayLawsComponent>(uid);

            if (comp.SiliconLaws != null && comp.SiliconLaws.SequenceEqual(laws))
                continue;

            comp.SiliconLaws = laws.Select(law => law.ShallowClone()).ToList();
            Dirty(uid, comp);
        }
    }

    // Pirate: match SiliconLawSystem.GetLaws provider order without changing LastLawProvider
    // or triggering SlavedBorgSystem's first-read side effects for a live player.
    private List<SiliconLaw> ReadLaws(EntityUid uid, SiliconLawBoundComponent bound)
    {
        if (!TryComp<SiliconLawProviderComponent>(uid, out var provider))
        {
            var transform = Transform(uid);
            if (!TryComp<SiliconLawProviderComponent>(_station.GetOwningStation(uid, transform), out provider)
                && !TryComp<SiliconLawProviderComponent>(transform.GridUid, out provider)
                && !TryComp<SiliconLawProviderComponent>(bound.LastLawProvider, out provider))
                return [];
        }

        return (provider.Lawset ?? _siliconLaws.GetLawset(provider.Laws)).Laws;
    }
}
