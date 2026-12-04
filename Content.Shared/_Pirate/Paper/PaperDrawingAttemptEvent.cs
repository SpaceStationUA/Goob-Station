// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Pirate.Paper;

[ByRefEvent]
public record struct PaperDrawingAttemptEvent(EntityUid Used, EntityUid User, bool Handled = false);
