// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Impstation (da3c96c51900eb7f1f97c882fdcfa8c373fe404f).

using Content.Shared.Actions;
using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.CrewChoice;

public sealed partial class PleebnarVisionEvent : InstantActionEvent;
public sealed partial class PleebnarTelepathyEvent : EntityTargetActionEvent;

[Serializable, NetSerializable]
public sealed partial class PleebnarTelepathyDoAfterEvent : SimpleDoAfterEvent;
