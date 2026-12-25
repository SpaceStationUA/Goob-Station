// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Reputation;
using Content.Shared.Store.Components;

namespace Content.Server.Store.Systems;

public sealed partial class StoreSystem
{
    private void OnStoreMindChanged(Entity<StoreComponent> store, ref StoreContractsMindChangedEvent args)
        => UpdateUserInterface(null, store.Owner, store.Comp);

    private void OnReputationChanged(Entity<ContractsComponent> mind, ref ReputationChangedEvent args)
        => RefreshAccountCatalogs(mind.Owner);

    /// <summary>
    /// A PDA and an implant can share reputation and per-buyer stock. Only open catalogues need an update.
    /// </summary>
    public void RefreshAccountCatalogs(EntityUid mind, EntityUid? except = null)
    {
        if (!TryComp<ContractsComponent>(mind, out var contracts))
            return;

        foreach (var store in contracts.Stores)
        {
            if (store != except && TryComp<StoreComponent>(store, out var component))
                UpdateUserInterface(null, store, component);
        }
    }
}
