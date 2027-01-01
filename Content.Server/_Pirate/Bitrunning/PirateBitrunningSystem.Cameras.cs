// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Mind;
using Robust.Shared.Enums;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningSystem
{
    internal bool IsActiveHelper(EntityUid avatar)
        => IsAvailable(avatar) && _grid != null && Transform(avatar).GridUid == _grid && _threats.IsActiveHelper(avatar);

    internal bool CanBroadcastAvatar(EntityUid avatar)
    {
        // Nova gives bodycams to runners and subcontractors only. A normal camera bypasses echolocation.
        if (ActiveConsole == null || _grid == null || _domain == null ||
            _domain.Id is "psyker_shuffle" or "psyker_zombies" ||
            !IsAvailable(avatar) || !HasComp<PirateBitrunningCombatantComponent>(avatar) ||
            Transform(avatar).ParentUid != _grid || MetaData(avatar).VisibilityMask != EyeComponent.DefaultVisibilityMask ||
            !_mobState.IsAlive(avatar) || !_playerManager.TryGetSessionByEntity(avatar, out var player) ||
            player.Status != SessionStatus.InGame)
            return false;

        if (!TryComp<PirateBitrunningAvatarComponent>(avatar, out var link))
            return _threats.IsActiveHelper(avatar);

        return TryComp<PirateBitrunningSessionComponent>(link.OwnerBody, out var session) && !session.Ending &&
               session.Console == ActiveConsole && session.Avatar == avatar &&
               TryComp<MindComponent>(session.Mind, out var mind) && mind.VisitingEntity == avatar &&
               mind.UserId == player.UserId;
    }
}
