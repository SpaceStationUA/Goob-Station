// SPDX-License-Identifier: AGPL-3.0-or-later
using Robust.Shared.GameStates;

namespace Content.Shared._Pirate.InvisiblePassenger;

/// <summary>Granted by the passenger's heart. Clothing and held items remain visible.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ArcaneInvisibilityComponent : Component;
