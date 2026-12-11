// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server.Radio;

/// <summary>
/// A message accepted for broadcast, with the radio alias already resolved.
/// Raised once on the transmitting server, regardless of receiver count.
/// </summary>
[ByRefEvent]
public readonly record struct StationRadioSpeechEvent(string Name, string Text, string Language);
