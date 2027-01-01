// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateNetpodComponent : Component
{
    [DataField]
    public TimeSpan EnterDelay = TimeSpan.FromSeconds(2);

    [DataField]
    public TimeSpan ClosingTime = TimeSpan.FromSeconds(1.7);

    [DataField]
    public TimeSpan OpeningTime = TimeSpan.FromSeconds(1.7);

    [DataField]
    public TimeSpan ExitDelay = TimeSpan.FromSeconds(3);

    [DataField]
    public TimeSpan DisconnectHealTime = TimeSpan.FromSeconds(10);

    [DataField]
    public TimeSpan DisconnectFullHealthTime = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan DisconnectStunTime = TimeSpan.FromSeconds(2);

    [DataField]
    public TimeSpan DisconnectBlindTime = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan DisconnectStaticVisionTime = TimeSpan.FromSeconds(2);

    [DataField]
    public TimeSpan EnterBlindTime = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan EnterStaticVisionTime = TimeSpan.FromSeconds(2);

    [DataField]
    public TimeSpan EnterScreenEffectTime = TimeSpan.FromSeconds(1.6);

    [DataField]
    public TimeSpan DisconnectScreenEffectTime = TimeSpan.FromSeconds(1.6);

    [DataField]
    public float ExitRadius = 1.5f;

    [DataField]
    public float PryTime = 15f;

    [DataField]
    public float HealingPerSecond = 4f;

    [DataField]
    public float HealingBloodPerSecond = 4f;

    public EntityUid? Occupant;
    public TimeSpan? ClosingEnd;
    public TimeSpan? OpeningEnd;
    public TimeSpan? AutoDisconnectEnd;
    public TimeSpan NextHeal;
    public bool Connected;
    public bool IsOpen = true;
    public PirateNetpodState State = PirateNetpodState.Open;
    public DoAfterId? EnterDoAfterId;
    public EntityUid? Overlay;
}

[Serializable, NetSerializable]
public enum PirateNetpodVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum PirateNetpodState : byte
{
    Open,
    Closing,
    Closed,
    ClosedActive,
    Opening,
    Off,
}

[Serializable, NetSerializable]
public sealed partial class PirateNetpodEnterDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class PirateNetpodPriedDoAfterEvent : DoAfterEvent
{
    [DataField]
    public NetEntity Occupant;

    private PirateNetpodPriedDoAfterEvent() { }

    public PirateNetpodPriedDoAfterEvent(NetEntity occupant) => Occupant = occupant;

    public override DoAfterEvent Clone() => new PirateNetpodPriedDoAfterEvent(Occupant);
}

[Serializable, NetSerializable]
public sealed partial class PirateBitrunnerExitDoAfterEvent : SimpleDoAfterEvent;

[Serializable, NetSerializable]
public sealed partial class PirateQuantumShutdownDoAfterEvent : SimpleDoAfterEvent;

[RegisterComponent]
public sealed partial class PirateBitrunningSessionComponent : Component
{
    public EntityUid Console;
    public EntityUid Avatar;
    public EntityUid Netpod;
    public EntityUid Mind;
    public bool Ending;
    public TimeSpan? OfflineSince;
    public DoAfterId? ExitDoAfterId;
    public TimeSpan NextExitAttempt;
}

[RegisterComponent]
public sealed partial class PirateBitrunningAvatarComponent : Component
{
    public EntityUid OwnerBody;
}

// Used by boss targeting and the predicted ally filter for lesser missiles.
[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunningCombatantComponent : Component;

// Pods only need updates during entry, a session or ejection.
[RegisterComponent]
public sealed partial class PirateActiveNetpodComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningExitMarkerComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningDeliveryPointComponent : Component
{
}

[RegisterComponent]
public sealed partial class PirateBitrunningCrateComponent : Component
{
    [DataField(required: true)]
    public EntProtoId DecryptedCrate;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateGondolaCrateComponent : Component;

[RegisterComponent]
public sealed partial class PirateQuantumServerComponent : Component
{
    [DataField]
    public int Stars;

    public int Scanner = 1;
    public int Capacitor = 1;
    public int Servos = 2;

    // Pirate keeps the link from observers to the crew opt-in on each physical server.
    public bool AllowGhostMessages;
    public readonly Dictionary<NetUserId, TimeSpan> NextMessage = new();
    public PirateQuantumServerVisualState VisualState = PirateQuantumServerVisualState.Idle;
}

[Serializable, NetSerializable]
public enum PirateQuantumServerVisuals : byte
{
    State,
}

[Serializable, NetSerializable]
public enum PirateQuantumServerVisualState : byte
{
    Off,
    Idle,
    Active,
    Cooling,
}

[RegisterComponent]
public sealed partial class PirateByteforgeComponent : Component
{
}

[Serializable, NetSerializable]
public enum PirateByteforgeVisuals : byte
{
    Flicker,
}

[RegisterComponent]
public sealed partial class PirateBitrunningSpawnMarkerComponent : Component
{
}

public readonly record struct PirateQuantumConsoleUpdateEvent;

/// <summary>
/// Temporary full-screen transition effect on the controlled mob when entering or leaving cyberspace.
/// </summary>
[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class PirateCyberspaceTransitionComponent : Component
{
    [DataField, AutoNetworkedField]
    public TimeSpan Duration = TimeSpan.FromSeconds(1.6);

    [DataField, AutoNetworkedField]
    public bool Returning;

    public TimeSpan EndTime;
}

[RegisterComponent, NetworkedComponent]
public sealed partial class PirateBitrunningEcholocationComponent : Component;
