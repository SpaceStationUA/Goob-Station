// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Banking;
using Content.Shared.Mind.Components;

namespace Content.Pirate.Server.Banking;

public sealed class StartingBankBalanceSystem : EntitySystem
{
    [Dependency] private readonly BankCardSystem _bankCard = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StartingBankBalanceComponent, MindAddedMessage>(OnMindAdded);
    }

    private void OnMindAdded(Entity<StartingBankBalanceComponent> ent, ref MindAddedMessage args)
    {
        // One account per body; mind swaps must not reset its balance.
        if (_bankCard.TryGiveFlatBalance(ent, ent.Comp.Balance))
            RemCompDeferred<StartingBankBalanceComponent>(ent);
        else
            Log.Warning($"Could not open a bank account for {ToPrettyString(ent)}: no ID card.");
    }
}
