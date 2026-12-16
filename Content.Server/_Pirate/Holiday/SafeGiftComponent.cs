// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Holiday;

[RegisterComponent]
public sealed partial class SafeGiftComponent : Component;

[ByRefEvent]
public readonly record struct SafeGiftOpenedEvent(EntityUid User, EntityUid Reward);
