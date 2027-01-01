// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Pirate.Explosion.Components;

/// <summary>
/// Charges with this component that go off together add up their damage,
/// instead of spending nearly all of the extra power on a wider blast.
/// </summary>
[RegisterComponent]
public sealed partial class StackingExplosiveComponent : Component;
