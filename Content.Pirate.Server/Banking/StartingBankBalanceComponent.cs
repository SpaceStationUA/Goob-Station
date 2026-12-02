// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Pirate.Server.Banking;

[RegisterComponent]
public sealed partial class StartingBankBalanceComponent : Component
{
    [DataField(required: true)]
    public int Balance;
}
