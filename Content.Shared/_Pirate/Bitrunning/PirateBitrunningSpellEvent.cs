// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Actions;

namespace Content.Shared._Pirate.Bitrunning;

public enum PirateBitrunningSpell : byte
{
    ProduceFlame,
    ProduceWater,
    DeathLoop,
    Adrenaline,
}

public sealed partial class PirateBitrunningSpellEvent : InstantActionEvent
{
    [DataField(required: true)]
    public PirateBitrunningSpell Spell;
}
