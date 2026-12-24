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

    public string? Domain;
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
            SpawnAttachedTo(prototype, coords);

        // The bonus belongs to the original run, even if the next simulation has already started.
        switch (ent.Comp.Domain)
        {
            case "vaporwave":
                for (var i = 0; i < 4; i++)
                    SpawnAttachedTo("SpaceCash500", coords);
                break;
            case "clown_planet":
                SpawnAttachedTo("BikeHorn", coords);
                break;
            case "xeno_nest":
                SpawnAttachedTo("PlushieXeno", coords);
                break;
            case "pipedream":
                SpawnAttachedTo("Plunger", coords);
                break;
            case "stairs_and_cliffs":
                SpawnAttachedTo("ClothingHeadHatUshanka", coords);
                SpawnAttachedTo("ClothingShoesSkates", coords);
                SpawnAttachedTo("ClothingShoesSkates", coords);
                break;
        }
    }
}
