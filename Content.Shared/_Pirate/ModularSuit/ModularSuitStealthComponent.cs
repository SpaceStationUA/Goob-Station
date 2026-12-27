// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.ModularSuit;

/// <summary>
/// Marks stealth currently provided by an active MOD module.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ModularSuitStealthComponent : Component;
