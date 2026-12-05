using Content.Shared.Atmos;
using Robust.Shared.GameObjects;
using Robust.Shared.Serialization;
using Robust.Shared.Serialization.Manager.Attributes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using Robust.Shared.ViewVariables;

namespace Content.Shared._Pirate.Sauna;

/// <summary>
/// Sauna oven: burn fuel (wood / paper), pour water on the rocks to get steam.
/// Port of /obj/structure/sauna_oven from SPLURT / Skyrat.
/// </summary>
[RegisterComponent]
public sealed partial class SaunaOvenComponent : Component
{
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public bool Lit;

    /// <summary>Remaining fuel, one unit is burned per update.</summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public int Fuel;

    /// <summary>Remaining "wet rock" updates. While above 0 steam is produced.</summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public int Water;

    /// <summary>The oven can only be lit while there is water on the rocks.</summary>
    [DataField]
    public bool RequireWaterToLight = true;

    /// <summary>The oven goes out when the water on the rocks runs out.</summary>
    [DataField]
    public bool StopWithoutWater = true;

    [DataField]
    public int MaxFuel = 3000;

    [DataField]
    public int PaperFuel = 5;

    /// <summary>Stack type id -> fuel per single item in the stack. Add more stack types in YAML if needed.</summary>
    [DataField]
    public Dictionary<string, int> StackFuel = new()
    {
        { "WoodPlank", 150 },
    };

    /// <summary>How much water (solution units) is taken per pour.</summary>
    [DataField]
    public int PourAmount = 5;

    /// <summary>How many update ticks one unit of water lasts.</summary>
    [DataField]
    public int WaterTicksPerUnit = 5;

    [DataField]
    public float SteamMoles = 10f;

    /// <summary>Temperature of the produced steam in Kelvin. Adjustable via alt-verbs.</summary>
    [DataField, ViewVariables(VVAccess.ReadWrite)]
    public float TargetTemperature = Atmospherics.T0C + 80f;

    [DataField]
    public float MinTemperature = Atmospherics.T0C + 60f;

    [DataField]
    public float MaxTemperature = Atmospherics.T0C + 110f;

    /// <summary>Step of one temperature change, in Kelvin (= degrees Celsius).</summary>
    [DataField]
    public float TemperatureStep = 5f;

    /// <summary>Steam is not produced if the tile pressure is above this.</summary>
    [DataField]
    public float MaxPressure = 2f * Atmospherics.OneAtmosphere;

    [DataField]
    public TimeSpan UpdateDelay = TimeSpan.FromSeconds(2);

    [DataField(customTypeSerializer: typeof(TimeOffsetSerializer))]
    public TimeSpan NextUpdate;
}

[Serializable, NetSerializable]
public enum SaunaOvenVisuals : byte
{
    Lit,
}

[Serializable, NetSerializable]
public enum SaunaOvenVisualLayers : byte
{
    Base,
    Glow,
}
