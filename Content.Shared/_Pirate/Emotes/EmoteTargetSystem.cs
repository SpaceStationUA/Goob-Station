// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Examine;
using Content.Shared.Interaction;
using Robust.Shared.Containers;

namespace Content.Shared._Pirate.Emotes;

/// <summary>
/// The wheel may only show a target's sprite and identity if the player can examine it.
/// Recheck on the server when the player selects a gesture or interaction.
/// </summary>
public sealed class EmoteTargetSystem : EntitySystem
{
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;

    public bool CanTarget(EntityUid source, EntityUid target)
    {
        if (TerminatingOrDeleted(target) || !TryComp<EyeComponent>(source, out var eye))
            return false;

        var mask = MetaData(target).VisibilityMask;
        if ((eye.VisibilityMask & mask) != mask)
            return false;

        return (_containers.IsInSameOrTransparentContainer(source, target, userSeeInsideSelf: true) ||
                _interaction.CanAccessViaStorage(source, target)) &&
               _examine.CanExamine(source, target);
    }
}
