// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

namespace Content.Pirate.Shared.DeepFryer.Components;

/// <summary>
/// Critical round items must survive a trip through the fryer.
/// </summary>
[RegisterComponent]
public sealed partial class DeepFryerImmuneComponent : Component;
