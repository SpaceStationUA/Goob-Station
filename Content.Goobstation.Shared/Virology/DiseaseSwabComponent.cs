namespace Content.Goobstation.Shared.Virology;

// Pirate: only the server reads the sample. PVS must not resolve a deleted sample as a network entity.
[RegisterComponent]
public sealed partial class DiseaseSwabComponent : Component
{
    /// <summary>
    /// EntityUid of the sampled disease.
    /// </summary>
    [ViewVariables]
    public EntityUid? DiseaseUid;
}
