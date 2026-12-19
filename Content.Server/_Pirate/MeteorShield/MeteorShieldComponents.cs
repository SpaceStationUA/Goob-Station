// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14 fbb8161b.
namespace Content.Server._Pirate.MeteorShield;

/// <summary>
/// Lists the satellites around the station, switches them and shows how much of the station they cover.
/// </summary>
[RegisterComponent, Access(typeof(MeteorShieldSystem))]
public sealed partial class MeteorShieldConsoleComponent : Component;
