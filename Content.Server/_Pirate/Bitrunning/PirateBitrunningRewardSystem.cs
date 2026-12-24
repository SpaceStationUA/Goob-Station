// SPDX-License-Identifier: AGPL-3.0-or-later

// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Shared.EntityTable;
using Content.Shared.EntityTable.EntitySelectors;
using Content.Shared.Storage.Components;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningRewardComponent : Component
{
    [DataField(required: true)]
    public EntityTableSelector Loot = default!;
}

public sealed class PirateBitrunningRewardSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly EntityTableSystem _tables = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningRewardComponent, StorageAfterOpenEvent>(OnOpened);
    }

    // Sealed caches sell for the contract price. Unpack the ore only when that price is forfeited.
    private void OnOpened(Entity<PirateBitrunningRewardComponent> ent, ref StorageAfterOpenEvent args)
    {
        RemComp<PirateBitrunningRewardComponent>(ent.Owner);
        _metaData.SetEntityDescription(ent.Owner, Loc.GetString("pirate-bitrunner-reward-unsealed"));
        if (TryComp<StaticPriceComponent>(ent, out var price))
            price.Price = 75;

        var coords = Transform(ent).Coordinates;
        foreach (var prototype in _tables.GetSpawns(ent.Comp.Loot))
            Spawn(prototype, coords);
    }
}
