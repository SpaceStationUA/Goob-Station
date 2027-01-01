// SPDX-License-Identifier: MIT
// Ported from Moffstation c76ab7b2, see LICENSE-Moffstation.txt.

namespace Content.Shared.Dice;

[ByRefEvent]
public sealed class DiceRolledEvent : EntityEventArgs
{
    public EntityUid? User;
}
