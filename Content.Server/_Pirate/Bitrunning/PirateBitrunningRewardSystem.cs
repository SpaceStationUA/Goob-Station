// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Shared.Stacks;
using Content.Shared.Storage.Components;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningRewardComponent : Component
{
    [DataField(required: true)]
    public EntProtoId Cash;

    [DataField]
    public int Stars = 1;

    public float Bonus = 1f;
    public string? Domain;
    public bool TechDisk;
}

public sealed class PirateBitrunningRewardSystem : EntitySystem
{
    [Dependency] private readonly MetaDataSystem _metaData = default!;
    [Dependency] private readonly SharedStackSystem _stacks = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningRewardComponent, StorageAfterOpenEvent>(OnOpened);
    }

    // Sealed caches sell for the contract price. Unpack the ore only when that price is forfeited.
    private void OnOpened(Entity<PirateBitrunningRewardComponent> ent, ref StorageAfterOpenEvent args)
    {
        var payout = ent.Comp;
        RemComp<PirateBitrunningRewardComponent>(ent.Owner);
        _metaData.SetEntityDescription(ent.Owner, Loc.GetString("pirate-bitrunner-reward-unsealed"));
        if (TryComp<StaticPriceComponent>(ent, out var price))
            price.Price = 75;

        var coords = Transform(ent).Coordinates;
        SpawnAttachedTo(payout.Cash, coords);
        if (payout.TechDisk)
            SpawnAttachedTo("TechnologyDiskRare", coords);

        var amount = payout.Bonus + payout.Stars;
        SpawnOre("SteelOre1", coords, amount * 3);
        SpawnOre("SpaceQuartz1", coords, amount * 2);
        if (payout.Stars > 1)
        {
            SpawnOre("SilverOre1", coords, amount * 0.7f);
            SpawnOre("TitaniumOre1", coords, amount * 0.5f);
        }
        if (payout.Stars > 2)
        {
            SpawnOre("PlasmaOre1", coords, amount);
            SpawnOre("GoldOre1", coords, amount * 0.6f);
            SpawnOre("UraniumOre1", coords, amount * 0.4f);
        }
        if (payout.Stars > 3)
        {
            SpawnOre("DiamondOre1", coords, amount * 0.3f);
            // Pirate's rare ore in place of bluespace crystals.
            SpawnOre("BananiumOre1", coords, amount * 0.2f);
        }

        switch (payout.Domain)
        {
            case "vaporwave":
                for (var i = 0; i < 4; i++)
                    SpawnAttachedTo("SpaceCash500", coords);
                break;
            case "ancient_milsim":
                SpawnAttachedTo("SpaceCash500", coords);
                SpawnAttachedTo("SpaceCash100", coords);
                break;
            case "beach_bar":
                SpawnAttachedTo("BeachBall", coords);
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
                SpawnAttachedTo("ClothingOuterWinterCoat", coords);
                SpawnAttachedTo("ClothingOuterWinterCoat", coords);
                break;
            case "abductor_ship":
                SpawnAttachedTo("PlushieAbductor", coords);
                break;
            case "fredingtonfastingbear":
                SpawnAttachedTo("FoodPizzaMeatSlice", coords);
                break;
            case "syndicate_assault":
                SpawnAttachedTo("PlushieNuke", coords);
                break;
            case "psyker_zombies":
                SpawnAttachedTo("ClothingHeadsetGrey", coords);
                break;
            case "bubblegum":
                SpawnAttachedTo("PlushieSharkPink", coords);
                break;
        }
    }

    private void SpawnOre(EntProtoId ore, EntityCoordinates coords, float amount)
    {
        var remaining = (int) MathF.Ceiling(amount * (0.5f + _random.NextFloat()));
        while (remaining > 0)
        {
            var stack = SpawnAttachedTo(ore, coords);
            var count = Math.Min(remaining, Math.Max(1, _stacks.GetMaxCount(stack)));
            _stacks.SetCount((stack, Comp<StackComponent>(stack)), count);
            remaining -= count;
        }
    }
}
