// SPDX-FileCopyrightText: 2026 Starlight contributors
// SPDX-License-Identifier: MIT

using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Silicons;

[Serializable, NetSerializable]
public sealed class BorgResetChassisBuiMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed partial class BorgResetChassisDoAfterEvent : SimpleDoAfterEvent;

/// <summary>
/// A reset chassis can select another type, but does not dispense fresh removable supplies.
/// </summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class BorgChassisResetComponent : Component;
