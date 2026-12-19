// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Shared._Pirate.Replay;
using Content.Shared.Silicons.Laws.Components;
using Content.Shared.Silicons.StationAi;
using Content.Shared.Verbs;

namespace Content.Client._Pirate.Replay;

// Silicon law windows are filled from recorded UI state, which only exists if the owner
// opened the window, so the state is rebuilt from ReplayLawsComponent where the recording has one.
public sealed partial class ReplayObserverSystem
{
    [Dependency] private readonly SharedStationAiSystem _stationAi = default!;

    private void AddLawVerbs(GetVerbsEvent<Verb> ev)
    {
        if (GetLawBearer(ev.Target) is { } bearer)
            AddViewerVerb(ev, SiliconLawsUiKey.Key, "replay-observer-verb-view-laws", "information.svg.192dpi.png", bearer);
    }

    // A station AI's laws are on the brain inside its core, which can't be clicked; the core or AI eye stands in for it.
    private EntityUid? GetLawBearer(EntityUid target)
    {
        if (HasComp<SiliconLawBoundComponent>(target))
            return target;

        var holder = target;
        var cores = AllEntityQuery<StationAiCoreComponent>();
        while (cores.MoveNext(out var core, out var coreComp))
        {
            if (coreComp.RemoteEntity != target)
                continue;

            holder = core;
            break;
        }

        if (!TryComp<StationAiHolderComponent>(holder, out var comp)
            || !_stationAi.TryGetHeld((holder, comp), out var held)
            || !HasComp<SiliconLawBoundComponent>(held))
            return null;

        return held;
    }

    private void ApplyLawState(EntityUid target, Enum key)
    {
        if (!TryComp<ReplayLawsComponent>(target, out var laws))
            return;

        if (key is SiliconLawsUiKey && laws.SiliconLaws != null)
            _ui.SetUiState(target, key, new SiliconLawBuiState(new(laws.SiliconLaws), null));
    }

    // Keep an open window current as the recording's laws change.
    private void OnReplayLawsUpdated(Entity<ReplayLawsComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (Observer is not { } observer)
            return;

        if (_ui.IsUiOpen(ent.Owner, SiliconLawsUiKey.Key, observer))
            ApplyLawState(ent, SiliconLawsUiKey.Key);
    }
}
