// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Emotes;
using Content.Shared.IdentityManagement;
using Content.Shared.Popups;
using Robust.Shared.Utility;

namespace Content.Server.Speech;

public sealed partial class EmotesMenuSystem
{
    [Dependency] private readonly EmoteTargetSystem _targets = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;

    private bool TryGetTarget(EntityUid source, NetEntity? netTarget, out string? name)
    {
        name = null;
        if (!TryGetEntity(netTarget, out var target) || !_targets.CanTarget(source, target.Value))
        {
            _popup.PopupEntity(Loc.GetString("pirate-emote-target-unavailable"), source, source);
            return false;
        }

        // Identity.Name already escapes markup once. SendEntityEmote strips a layer before
        // embedding the action in the final chat markup.
        name = FormattedMessage.EscapeText(Identity.Name(target.Value, EntityManager));
        return true;
    }
}
