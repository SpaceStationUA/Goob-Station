using Content.Shared._Pirate.CustomMarkings;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Markings;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Mobs;
using Robust.Shared.Enums;
using Robust.Shared.GameStates;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;

namespace Content.Goobstation.Shared.ObraDinn;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class ObraDinnBodyComponent : Component
{

    /// <summary>
    /// range of witnesses we store
    /// </summary>
    [DataField]
    public float WitnessRange = 4f;

    // Pirate: witness data and exact time belong to the current round, not saved grids.
    public readonly List<ObraDinnWitness> Witnesses = new();
    public TimeSpan TimeOfDeath;

    /// <summary>
    /// Where it happened
    /// </summary>
    // Pirate: the scene can outlive its grid. Keep the network ID for this round only.
    [AutoNetworkedField]
    public NetCoordinates? Location;

    /// <summary>
    /// Map where it happened
    /// </summary>
    [AutoNetworkedField]
    public MapId? Map;
}

// Pirate: position and facing are relative to the same grid, even on a rotating shuttle.
public readonly record struct ObraDinnWitness(
    EntProtoId Prototype,
    EntityCoordinates Loc,
    Angle Rotation,
    string Name,
    MobState MobState,
    Angle? HorizontalRotation,
    ObraDinnAppearance? Appearance);

// Pirate: capture only visual data. The witness may change appearance or disappear before playback.
public sealed class ObraDinnAppearance(HumanoidAppearanceComponent source)
{
    private readonly ProtoId<SpeciesPrototype> _species = source.Species;
    private readonly Sex _sex = source.Sex;
    private readonly Gender _gender = source.Gender;
    private readonly int _age = source.Age;
    private readonly float _height = source.Height;
    private readonly float _width = source.Width;
    private readonly Color _skin = source.SkinColor;
    private readonly Color _eyes = source.EyeColor;
    private readonly MarkingSet _markings = new(source.MarkingSet);
    private readonly Dictionary<HumanoidVisualLayers, CustomBaseLayerInfo>? _layers =
        source.CustomBaseLayers.Count == 0 ? null : new(source.CustomBaseLayers);
    private readonly List<CustomMarking>? _custom = VisibleMarkings(source);
    private readonly HashSet<HumanoidVisualLayers>? _hidden =
        source.PermanentlyHidden.Count == 0 ? null : new(source.PermanentlyHidden);

    // The wearer can hide artwork without removing it from CustomMarkings.
    private static List<CustomMarking>? VisibleMarkings(HumanoidAppearanceComponent source)
    {
        List<CustomMarking>? visible = null;
        foreach (var marking in source.CustomMarkings)
        {
            if (!source.HiddenCustomMarkings.Contains(marking))
                (visible ??= new()).Add(marking);
        }

        return visible;
    }

    public void ApplyTo(HumanoidAppearanceComponent echo)
    {
        echo.Species = _species;
        echo.Sex = _sex;
        echo.Gender = _gender;
        echo.Age = _age;
        echo.Height = _height;
        echo.Width = _width;
        echo.SkinColor = _skin;
        echo.EyeColor = _eyes;
        echo.MarkingSet = new(_markings);
        if (_layers != null)
            echo.CustomBaseLayers = new(_layers);
        if (_custom != null)
            echo.CustomMarkings = new(_custom);
        if (_hidden != null)
            echo.PermanentlyHidden = new(_hidden);
    }
}
