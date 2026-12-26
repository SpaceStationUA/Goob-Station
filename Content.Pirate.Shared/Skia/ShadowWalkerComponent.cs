// SPDX-FileCopyrightText: 2026 TehFlaminTaco, Delta-V contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Shared.GameStates;
using Robust.Shared.Timing;

namespace Content.Pirate.Shared.Skia;

/// <summary>
/// Allows the walker to pass through obstacles when entering them from darkness.
/// Controllers and projectiles keep their normal collisions.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ShadowWalkerComponent : Component
{
    /// <summary>
    /// Light level below which an object counts as bathed in darkness.
    /// If the entity has a <c>SkiaLightLevelHealthComponent</c> its DarkThreshold is used
    ///   instead, so objects are passable exactly where the entity would heal.
    /// </summary>
    [DataField]
    public float DarkThreshold = 0.3f;

    /// <summary>
    /// Objects we're currently in. Objects in this list are never solid until we fully leave.
    /// </summary>
    [AutoNetworkedField]
    public HashSet<EntityUid> PassableEntities = [];

    [AutoNetworkedField]
    public bool WasDark;

    /// <summary>
    /// Light level for this tick, to avoid re-calculating for more than one collision a tick.
    /// </summary>
    public GameTick LastLightCheckTick = GameTick.Zero;

    public float LastLightLevel;
}
