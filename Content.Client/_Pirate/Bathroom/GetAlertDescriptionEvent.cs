// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Alert;

namespace Content.Client._Pirate.Bathroom;

/// <summary>
/// Raised on the local player when an alert's tooltip opens, so that it can show current values.
/// </summary>
[ByRefEvent]
public record struct GetAlertDescriptionEvent(AlertPrototype Alert, string Description);
