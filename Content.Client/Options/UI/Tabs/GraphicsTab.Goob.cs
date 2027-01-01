using Content.Goobstation.Common.CCVar;

namespace Content.Client.Options.UI.Tabs;

public sealed partial class GraphicsTab
{
    private const float MaxFilmGrain = 0.2f;

    private void AddGoobOptions()
    {
        // Pirate uses its own bloom and adaptive graphics presets.
        Control.AddOptionCheckBox(GoobCVars.SoftLight, SoftLightCheckBox);
        Control.AddOptionCheckBox(GoobCVars.BounceLight, BounceLightCheckBox);
        Control.AddOptionCheckBox(GoobCVars.DustMotes, DustMotesCheckBox);
        Control.AddOptionCheckBox(GoobCVars.AreaTints, AreaTintsCheckBox);
        Control.AddOptionCheckBox(GoobCVars.Vignette, VignetteCheckBox);
        Control.AddOptionPercentSlider(GoobCVars.VignetteStrength, VignetteStrengthSlider);
        Control.AddOptionCheckBox(GoobCVars.FilmGrain, FilmGrainCheckBox);
        Control.AddOptionPercentSlider(GoobCVars.FilmGrainStrength, FilmGrainStrengthSlider, max: MaxFilmGrain);
        Control.AddOptionCheckBox(GoobCVars.HitColorSplit, HitColorSplitCheckBox);
        Control.AddOptionCheckBox(GoobCVars.RadiationGrain, RadiationGrainCheckBox);
    }
}
