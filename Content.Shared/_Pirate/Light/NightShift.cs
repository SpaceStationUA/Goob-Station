// SPDX-License-Identifier: MIT
// Starlight #7036. Keep the bulb's original color and power rating intact.
using Content.Shared.Light.Components;
using Robust.Shared.GameStates;

namespace Content.Shared.Light.EntitySystems;

[RegisterComponent, NetworkedComponent]
public sealed partial class NightLightingDimmedComponent : Component;

public abstract partial class SharedPoweredLightSystem
{
    public void SetNightLighting(Entity<PoweredLightComponent> light, bool dimmed)
    {
        if (dimmed)
            EnsureComp<NightLightingDimmedComponent>(light);
        else
            RemComp<NightLightingDimmedComponent>(light);

        UpdateLight(light.Owner, light.Comp, quiet: true);
    }

    private static readonly Color NightTint = Color.FromHex("#FFDDCC");
}
