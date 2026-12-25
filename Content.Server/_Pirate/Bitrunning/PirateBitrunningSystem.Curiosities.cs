// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningCuriosityComponent : Component;

public sealed partial class PirateBitrunningSystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    private readonly List<EntityUid> _curiosities = new();
    private readonly List<EntProtoId> _secondaryLoot = new();

    private void SetCuriosityRewards(string domain)
    {
        switch (domain)
        {
            case "stairs_and_cliffs":
                _secondaryLoot.AddRange(["ClothingShoesSkates", "ClothingShoesSkates", "ClothingHeadHatUshanka"]);
                break;
            case "fredingtonfastingbear":
                _secondaryLoot.Add("CassetteTape");
                break;
            case "island_brawl":
                _secondaryLoot.AddRange(["BeachBall", "BeachBall", "ClothingShoesSandals",
                    "ClothingEyesGlassesSunglasses", "RevolverCapGun", "PirateBitrunnerSmgDisk"]);
                break;
            case "ancient_milsim":
                for (var i = 0; i < 15; i++)
                    _secondaryLoot.Add(i < 3 ? "PirateBitrunnerMilsimDisk" : "SpaceCash100");
                break;
        }
    }

    private void DeliverCuriosities(EntityUid console)
    {
        // Only loose cases on a pad count. A runner crossing the pad keeps the contents of their bag.
        for (var i = _curiosities.Count - 1; i >= 0 && _secondaryLoot.Count > 0; i--)
        {
            var item = _curiosities[i];
            if (!IsAvailable(item))
            {
                _curiosities.RemoveAt(i);
                continue;
            }

            if (Transform(item).ParentUid != _grid)
                continue;

            foreach (var point in _goals)
            {
                if (!InDomainRange(item, point, 0.75f))
                    continue;

                _curiosities.RemoveAt(i);
                QueueDel(item);
                var output = FindOutput(console);
                SpawnAttachedTo(_random.PickAndTake(_secondaryLoot), Transform(output).Coordinates);
                if (output != console)
                    FlickerByteforge(output);
                break;
            }
        }
    }
}
