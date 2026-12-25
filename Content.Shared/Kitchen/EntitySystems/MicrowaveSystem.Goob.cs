using Content.Goobstation.Common.Kitchen;
using Content.Shared.Kitchen.Components; // Pirate
using Content.Shared._Pirate.Knowledge; // Pirate

namespace Content.Shared.Kitchen.EntitySystems;

public abstract partial class MicrowaveSystem
{
    private readonly Dictionary<EntityUid, EntityUid> _goobCooks = new();

    private void GoobRememberCook(EntityUid microwave, EntityUid? user)
    {
        if (_net.IsClient)
            return;

        if (user is { } cook)
            _goobCooks[microwave] = cook;
        else
            _goobCooks.Remove(microwave);
    }

    private void GoobRaiseCooked(EntityUid microwave, PortionedRecipe portion)
    {
        var count = portion.Count; // Pirate
        if (_net.IsClient)
            return;

        if (!_goobCooks.Remove(microwave, out var cook) || count == 0 || TerminatingOrDeleted(cook))
            return;

        var ev = new FoodCookedEvent(microwave, (int) count);
        RaiseLocalEvent(cook, ref ev);

        // Pirate: award experience once per finished batch.
        var cooked = new CookedFoodEvent(cook, ProtoMan.Index(portion.Recipe).Result, (int) count);
        RaiseLocalEvent(cook, ref cooked);
    }

    private void GoobRaiseMealSpawned(EntityUid meal, MicrowaveMealRecipePrototype recipe)
    {
        var ev = new MealSpawnedEvent(meal, recipe.Complexity, recipe.Buff);
        RaiseLocalEvent(ref ev);
    }
}
