// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.StationAi;

/// <summary>
/// A personal device that cannot be removed from the AI or operated by another user.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class StationAiPdaComponent : Component;
