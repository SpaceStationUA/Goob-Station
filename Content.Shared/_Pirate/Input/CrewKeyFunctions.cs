// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Input;

namespace Content.Shared._Pirate.Input;

[KeyFunctions]
public sealed class CrewKeyFunctions
{
    public static readonly BoundKeyFunction InteractWithOtherHand = "InteractWithOtherHand";
    public static readonly BoundKeyFunction RMCPushup = "RMCPushup";
    public static readonly BoundKeyFunction RMCWeakPushup = "RMCWeakPushup";
    public static readonly BoundKeyFunction RMCPushupRoutine = "RMCPushupRoutine";
    public static readonly BoundKeyFunction CycleLanguage = "CycleLanguage";
    public static readonly BoundKeyFunction NanoChatNavigateUp = "NanoChatNavigateUp";
    public static readonly BoundKeyFunction NanoChatNavigateDown = "NanoChatNavigateDown";
    public static readonly BoundKeyFunction NanoChatNavigateUpUnread = "NanoChatNavigateUpUnread";
    public static readonly BoundKeyFunction NanoChatNavigateDownUnread = "NanoChatNavigateDownUnread";
}
