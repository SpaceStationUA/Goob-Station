// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Administration.Ghost;
using Content.Shared.Administration;

namespace Content.Shared.Follower;

public sealed partial class FollowerSystem
{
    public bool CanGhostFollow(EntityUid observer, EntityUid target)
    {
        // Following a held item or another orbiting ghost also follows its parent.
        while (target.IsValid() && TryComp<TransformComponent>(target, out var transform))
        {
            if (TryComp<AdminGhostComponent>(target, out var admin) && admin.Hidden)
                return HasComp<AdminGhostComponent>(observer) && _adminManager.HasAdminFlag(observer, AdminFlags.Admin);

            target = transform.ParentUid;
        }

        return true;
    }
}
