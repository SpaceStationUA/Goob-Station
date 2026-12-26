// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Pirate.Shared.Skia;
using Content.Server.Light.Components;
using Content.Shared.Light.Components;
using Content.Shared.IgnitionSource;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.Skia;

public sealed class SkiaExpendableLightEnergySystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SkiaExpendableLightComponent, IgnitionEvent>(OnIgnition);
        SubscribeLocalEvent<ExpendableLightComponent, SkiaGetLightEnergyEvent>(OnGetLightEnergy);
    }

    private void OnIgnition(Entity<SkiaExpendableLightComponent> ent, ref IgnitionEvent args)
    {
        ent.Comp.LitAt = args.Ignite ? _timing.CurTime : null;
    }

    private void OnGetLightEnergy(Entity<ExpendableLightComponent> entity, ref SkiaGetLightEnergyEvent args)
    {
        if (!TryComp<SkiaExpendableLightComponent>(entity, out var data))
            return;

        switch (entity.Comp.CurrentState)
        {
            case ExpendableLightState.Lit:
                // Refuelling a burning torch extends its lifetime without restarting its fade-in.
                var elapsed = data.LitAt is { } start
                    ? (_timing.CurTime - start).TotalSeconds
                    : entity.Comp.GlowDuration.TotalSeconds - entity.Comp.StateExpiryTime;
                var rise = data.FadeInDuration > 0 ? Math.Clamp((float) elapsed / data.FadeInDuration, 0f, 1f) : 1f;
                args.LightEnergy = float.Lerp(data.InitialEnergy ?? data.LitEnergy, data.LitEnergy, rise);
                args.LightRadius = float.Lerp(data.InitialRadius ?? data.LitRadius, data.LitRadius, rise);
                break;
            case ExpendableLightState.Fading:
                var duration = (float) entity.Comp.FadeOutDuration.TotalSeconds;
                var fade = data.VisualFadeOut ?? duration;
                var fall = fade > 0 ? Math.Clamp((duration - entity.Comp.StateExpiryTime) / fade, 0f, 1f) : 1f;
                args.LightEnergy = float.Lerp(data.LitEnergy, data.FinalEnergy ?? data.LitEnergy, fall);
                args.LightRadius = float.Lerp(data.LitRadius, data.FinalRadius, fall);
                break;
        }
    }
}
