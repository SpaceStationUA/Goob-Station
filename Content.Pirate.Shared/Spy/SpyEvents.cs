// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;
using Content.Shared.DoAfter;

namespace Content.Pirate.Shared.Spy;

[Serializable, NetSerializable]
public sealed partial class SpyStealDoAfterEvent : DoAfterEvent
{
    [DataField]
    public ProtoId<SpyBountyPrototype> Bounty;

    [DataField]
    public NetEntity Rule;

    [DataField]
    public NetEntity StealTarget;

    [DataField]
    public int Generation;

    public SpyStealDoAfterEvent() { }

    public SpyStealDoAfterEvent(ProtoId<SpyBountyPrototype> bounty, NetEntity rule, NetEntity stealTarget, int generation)
    {
        Bounty = bounty;
        Rule = rule;
        Generation = generation;
        StealTarget = stealTarget;
    }

    public override DoAfterEvent Clone() => new SpyStealDoAfterEvent(Bounty, Rule, StealTarget, Generation);
}


[Serializable, NetSerializable]
public sealed partial class SpyMakeUplinkDoAfterEvent : SimpleDoAfterEvent;
