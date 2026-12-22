// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Administration;

namespace Content.Shared._Pirate.Administration;

public static class AnnouncementPermissions
{
    public const AdminFlags CentCom = AdminFlags.Admin | AdminFlags.CentComChat;
    public const AdminFlags Moderator = AdminFlags.Admin | AdminFlags.Moderator;

    public static bool CanSend(AdminData? admin, AdminAnnounceType type)
    {
        if (admin == null)
            return false;

        return type switch
        {
            AdminAnnounceType.Station => admin.HasFlag(CentCom) || admin.HasFlag(Moderator),
            AdminAnnounceType.Server => admin.HasFlag(Moderator),
            _ => false,
        };
    }
}
