// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Eui;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Administration.PlayersDashboard;

[Serializable, NetSerializable]
public sealed class PlayersDashboardState : EuiStateBase
{
    public int Total;
    public int Queue;
    public int Lobby;
    public int Playing;
    public int Ghosts;
    public int AdminGhosts;
    public int Admins;
}
