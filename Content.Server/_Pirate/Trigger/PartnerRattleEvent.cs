// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Trigger;

/// <summary>A validated Lavaland implant signal, independent of radio delivery.</summary>
[ByRefEvent]
public readonly record struct PartnerRattleEvent(EntityUid Patient);
