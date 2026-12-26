// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Bitrunning;

[RegisterComponent]
public sealed partial class PirateBitrunningCuriosityComponent : Component;

[RegisterComponent]
public sealed partial class PirateBitrunningShuffleCrateComponent : Component;

public sealed partial class PirateBitrunningSystem
{
    [Dependency] private readonly IRobustRandom _random = default!;
    private readonly List<EntityUid> _curiosities = new();
    private readonly List<EntProtoId> _secondaryLoot = new();

    // Nova's crate_replacer only swaps with warehouse crates. Leave the safehouse and mimics in place.
    private bool ShuffleCache(EntityUid cache)
    {
        var name = Loc.GetString("pirate-bitrunning-unidentified-crate");
        var count = 0;
        EntityUid? chosen = null;
        var crates = EntityQueryEnumerator<PirateBitrunningShuffleCrateComponent, TransformComponent>();
        while (crates.MoveNext(out var uid, out _, out var transform))
        {
            if (transform.GridUid != _grid)
                continue;

            _metaData.SetEntityName(uid, name);
            if (_random.Next(++count) == 0)
                chosen = uid;
        }

        if (chosen is not { } other)
            return false;

        var original = Transform(cache).Coordinates;
        _transform.SetCoordinates(cache, Transform(other).Coordinates);
        _transform.SetCoordinates(other, original);
        return true;
    }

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

                if (FindOutput(console) is not { } output)
                    return;

                _curiosities.RemoveAt(i);
                QueueDel(item);
                SpawnAttachedTo(_random.PickAndTake(_secondaryLoot), Transform(output).Coordinates);
                FlickerByteforge(output);
                break;
            }
        }
    }
}
