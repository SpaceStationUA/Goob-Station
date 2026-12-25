// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Examine;
using Content.Shared.IdentityManagement;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Utility;

namespace Content.Server.Speech;

public sealed partial class EmotesMenuSystem
{
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private bool TryGetTarget(EntityUid source, NetEntity? netTarget, out string? name)
    {
        name = null;
        if (!TryGetEntity(netTarget, out var target) || !CanTarget(source, target.Value))
        {
            _popup.PopupEntity(Loc.GetString("pirate-emote-target-unavailable"), source, source);
            return false;
        }

        // Identity.Name already escapes markup once. SendEntityEmote strips a layer before
        // embedding the action in the final chat markup.
        name = FormattedMessage.EscapeText(Identity.Name(target.Value, EntityManager));
        return true;
    }

    internal bool CanTarget(EntityUid source, EntityUid target)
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
