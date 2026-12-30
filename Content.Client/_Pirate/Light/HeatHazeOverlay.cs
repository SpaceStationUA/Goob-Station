// SPDX-FileCopyrightText: 2017-2026 Space Wizards Federation
// SPDX-FileCopyrightText: 2024-2026 Starlight
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Client.Graphics;
using Content.Shared._Pirate.CCVars;
using Content.Shared.CCVar;
using Robust.Client.Graphics;
using Robust.Shared.Configuration;
using Robust.Shared.Enums;
using Robust.Shared.Graphics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.Light;

public sealed partial class HeatHazeOverlay : Overlay
{
    [Dependency] private readonly IEntityManager _entMan = default!;
    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IConfigurationManager _cfg = default!;
    [Dependency] private readonly IClyde _clyde = default!;
    [Dependency] private readonly ILightManager _lightManager = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private readonly SharedTransformSystem _xform;
    private readonly SharedMapSystem _map;
    private readonly ShaderInstance _heatShader;
    private readonly OverlayResourceCache<CachedResources> _resources = new();
    private static readonly TextureSampleParameters _smoothSampling = new() { Filter = true };

    public override OverlaySpace Space => OverlaySpace.WorldSpace;
    public override bool RequestScreenTexture => true;

    public HeatHazeOverlay()
    {
        IoCManager.InjectDependencies(this);
        ZIndex = -9; // Distort the scene before bloom.
        _xform = _entMan.System<SharedTransformSystem>();
        _map = _entMan.System<SharedMapSystem>();
        _heatShader = _proto.Index<ShaderPrototype>("PirateHeatHaze").InstanceUnique();
        InitializeHeatHazeQueries();
    }

    private Box2? _effectBounds;

    private void IncludeBounds(Box2 bounds)
    {
        _effectBounds = _effectBounds?.Union(bounds) ?? bounds;
    }

    private bool HeatEnabled => _cfg.GetCVar(PirateVars.HeatHaze) && !_cfg.GetCVar(CCVars.ReducedMotion);

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        if (!HeatEnabled || args.MapId == MapId.Nullspace || args.Viewport.Eye == null)
            return false;

        return CollectHeatSpots(args.MapId, args.WorldBounds, args.WorldAABB.Enlarged(FireHeatRadius)) > 0;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null || args.Viewport.Eye is not { } eye || _effectBounds is not { } bounds)
            return;

        var useFov = eye.DrawLight && eye.DrawFov && _lightManager.Enabled && _lightManager.DrawHardFov &&
            _entMan.TryGetComponent<MapComponent>(args.MapUid, out var map) && map.LightingEnabled;
        _heatShader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _heatShader.SetParameter("HEAT_TEXTURE", DrawHeat(args));
        _heatShader.SetParameter("FOV_TEXTURE", args.Viewport.FovRenderTarget.Texture);
        _heatShader.SetParameter("fovEnabled", useFov ? 1f : 0f);
        _heatShader.SetParameter("eyePosition", eye.Position.Position);

        args.WorldBounds.GetCorners(out var bottomLeft, out var bottomRight, out _, out var topLeft);
        _heatShader.SetParameter("worldOrigin", bottomLeft);
        _heatShader.SetParameter("worldAxisX", bottomRight - bottomLeft);
        _heatShader.SetParameter("worldAxisY", topLeft - bottomLeft);
        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_heatShader);
        // Include one extra heat-mask pixel for linear sampling.
        var pixels = args.Viewport.Size;
        var padding = MathF.Max((bottomRight - bottomLeft).Length() / pixels.X,
            (topLeft - bottomLeft).Length() / pixels.Y) / HeatScale;
        handle.DrawRect(bounds.Enlarged(padding), Color.White);
        handle.UseShader(null);
    }

    protected override void DisposeBehavior()
    {
        _resources.Dispose();
        base.DisposeBehavior();
    }

    private sealed class CachedResources : IDisposable
    {
        public IRenderTexture? Heat;

        public void Dispose()
        {
            Heat?.Dispose();
        }
    }
}
