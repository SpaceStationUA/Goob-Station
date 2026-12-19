// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Shared.Silicons.Laws;
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.Replay;

/// <summary>
/// Copy of an entity's silicon laws for replay viewers. Laws otherwise only reach clients when
/// the silicon opens its laws window. Session-specific and refused to every real player, so only replays receive it.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(true)]
public sealed partial class ReplayLawsComponent : Component
{
    public override bool SessionSpecific => true;

    [AutoNetworkedField]
    public List<SiliconLaw>? SiliconLaws;
}
