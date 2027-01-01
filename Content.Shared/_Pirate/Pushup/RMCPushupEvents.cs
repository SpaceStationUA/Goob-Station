// SPDX-FileCopyrightText: 2023-2026 RMC-14
// SPDX-License-Identifier: MIT

using Content.Shared.DoAfter;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Pushup;

[Serializable, NetSerializable]
public sealed partial class RMCPushupDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed class RMCPushupSelectedEvent(RMCPushupForm form) : EntityEventArgs
{
    public readonly RMCPushupForm Form = form;
}

[Serializable, NetSerializable]
public sealed class RMCPushupMenuEvent : EntityEventArgs;
