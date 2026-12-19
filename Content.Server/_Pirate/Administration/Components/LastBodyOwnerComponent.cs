// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Network;

namespace Content.Server._Pirate.Administration.Components;

/// <summary>
/// Server-only snapshot for admin logs and AHelp. A mind can outlive its old body,
/// change users, or be deleted. Visiting an entity does not transfer ownership.
/// </summary>
[RegisterComponent]
public sealed partial class LastBodyOwnerComponent : Component
{
    public NetUserId UserId;
}
