// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.DoAfter;
using Robust.Shared.Network;

namespace Content.Server._Pirate.Bitrunning;

/// <summary>Ask the domain owner to register a spawn or spend one available connection.</summary>
[ByRefEvent]
public record struct PirateBitrunningSupportEvent(EntityUid? Anchor = null, bool CheckOnly = false, bool DomainOnly = false)
{
    public bool Allowed;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningThreatMeterComponent : Component
{
    public int Score;
}

[RegisterComponent]
public sealed partial class PirateBitrunningSupportComponent : Component
{
    [DataField]
    public bool Anchor;

    public EntityUid? Offer;
}

public enum PirateBitrunningThreatRole : byte
{
    DomainActor,
    Helper,
    CyberPolice,
    CyberTac,
    Netguardian,
}

/// <summary>Placed on a domain NPC or a short-lived invitation for a specific target.</summary>
[RegisterComponent]
public sealed partial class PirateBitrunningThreatOfferComponent : Component
{
    public PirateBitrunningThreatRole Role;
    public EntityUid Target;
    public EntityUid Caller;
    public TimeSpan Expires;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningThreatActorComponent : Component
{
    public PirateBitrunningThreatRole Role;
    public EntityUid TemporaryMind;
    public EntityUid PreviousMind;
    public NetUserId User;
    public EntityUid? Forge;
    public EntityUid? Goal;
    public DoAfterId? Breach;
    public bool BlocksObjectives => Role != PirateBitrunningThreatRole.Helper;
    public bool Glitch => Role is PirateBitrunningThreatRole.CyberPolice
        or PirateBitrunningThreatRole.CyberTac or PirateBitrunningThreatRole.Netguardian;
}

[RegisterComponent, UnsavedComponent]
public sealed partial class PirateBitrunningThreatEscapeComponent : Component
{
    public EntityUid Forge;
    public bool Mechanical;
    public bool Slowed;
}
