// SPDX-FileCopyrightText: 2025 _kote
// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Shared.Input;

namespace Content.Shared._Pirate.Input;

[KeyFunctions]
public sealed class PosingKeyFunctions
{
    public static readonly BoundKeyFunction TogglePosing = "TogglePosing";
    public static readonly BoundKeyFunction PosingOffsetLeft = "PosingOffsetLeft";
    public static readonly BoundKeyFunction PosingOffsetRight = "PosingOffsetRight";
    public static readonly BoundKeyFunction PosingOffsetUp = "PosingOffsetUp";
    public static readonly BoundKeyFunction PosingOffsetDown = "PosingOffsetDown";
    public static readonly BoundKeyFunction PosingRotateNegative = "PosingRotateNegative";
    public static readonly BoundKeyFunction PosingRotatePositive = "PosingRotatePositive";
}
