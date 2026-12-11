// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Mind;
using Content.Shared.Mobs.Components;
using Content.Shared.SSDIndicator;

namespace Content.Server._Pirate.Contracts;

/// <summary>Contract turn-ins delete their contents, including nested containers and implants.</summary>
public sealed class ContractTargetSystem : EntitySystem
{
    [Dependency] private readonly SharedMindSystem _mind = default!;

    /// <summary>Allow an unplayed NPC as the target itself, never another mob inside it.</summary>
    public bool IsOccupied(EntityUid item)
    {
        if (_mind.TryGetMind(item, out _, out _) ||
            TryComp<SSDIndicatorComponent>(item, out var indicator) && indicator.HadPlayer)
            return true;

        var children = Transform(item).ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (HasComp<MobStateComponent>(child) || IsOccupied(child))
                return true;
        }

        return false;
    }
}
