// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.Funeral;

/// <summary>The humanoid has previously had a player-controlled mind.</summary>
[RegisterComponent]
public sealed partial class FuneralHistoryComponent : Component;

[RegisterComponent, NetworkedComponent]
public sealed partial class FuneralHolyComponent : Component;

[ByRefEvent]
public record struct CremationOutputEvent(EntProtoId OutputPrototype);
