namespace Content.Server.Atmos.EntitySystems;

public sealed partial class GasTileOverlaySystem
{
    private const float FullAirMoles = 75f;
    private const float NoAirMoles = 5f;
    private const float ThinnessTolerance = 0.75f;

    private static byte GetAirThinness(float moles, byte previous) // Pirate: share total with thermal overlay.
    {
        var thinness = (FullAirMoles - moles) / (FullAirMoles - NoAirMoles) * MaxAirThinness;
        if (thinness <= 0f)
            return 0;

        if (thinness >= MaxAirThinness)
            return MaxAirThinness;

        return MathF.Abs(thinness - previous) < ThinnessTolerance ? previous : (byte) MathF.Round(thinness);
    }
}
