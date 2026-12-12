// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Graphics;
using Content.Pirate.Shared.Spy;
using Robust.Shared.Timing;

using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Prototypes;


namespace Content.Pirate.Client.Spy;

public sealed partial class ScannerSystem : EntitySystem
{
    [Dependency] private IOverlayManager _overlayMan = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private TransformSystem _transform = default!;

    public static readonly ProtoId<ShaderPrototype> ScanShader = "Scan";
    private ShaderInstance _shader = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BeingScannedComponent, BeforePostShaderRenderEvent>(OnBeforeRender);
        SubscribeLocalEvent<BeingScannedComponent, ComponentStartup>(OnScannedStartup);
        SubscribeLocalEvent<BeingScannedComponent, ComponentShutdown>(OnScannedShutdown);
        SubscribeLocalEvent<ActiveScannerComponent, ComponentShutdown>(OnScannerShutdown);
        SubscribeLocalEvent<ActiveScannerComponent, AfterAutoHandleStateEvent>(OnState);

        _overlayMan.AddOverlay(new ScannerOverlay());
        _shader = ProtoMan.Index(ScanShader).InstanceUnique();
    }

    public override void Shutdown()
    {
        base.Shutdown();

        _overlayMan.RemoveOverlay<ScannerOverlay>();
    }

    private void OnBeforeRender(Entity<BeingScannedComponent> ent, ref BeforePostShaderRenderEvent args)
    {
        if (args.Id != ScanShader.Id)
            return;

        if (!Exists(ent.Comp.Scanner) || !TryComp<ActiveScannerComponent>(ent.Comp.Scanner, out var scanner))
            return;

        var ratio = InverseLerp(scanner.ScanStartTime, scanner.ScanEndTime, _timing.CurTime);
        args.Shader.SetParameter("ratio", ratio);
        ent.Comp.Ratio = ratio;
        var zoom = 1f;
        var eyeRot = Angle.Zero;

        if (args.Viewport.Eye is { } eye)
        {
            eyeRot = eye.Rotation;
            zoom = eye.Zoom.X;
        }

        var rot = args.Sprite.Rotation - eyeRot;
        if (!args.Sprite.NoRotation)
            rot -= _transform.GetWorldRotation(ent);

        args.Shader.SetParameter("angle", (float) rot.Theta);
        args.Shader.SetParameter("zoom", zoom);
    }

    private void OnScannedShutdown(Entity<BeingScannedComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent))
            return;

        _sprite.RemovePostShader(ent.Owner, ScanShader.Id);
    }

    private void OnScannedStartup(Entity<BeingScannedComponent> ent, ref ComponentStartup args)
    {
        _sprite.SetPostShader(ent.Owner,
            new SpriteComponent.PostShaderArgs(ScanShader.Id, _shader)
            {
                RaiseShaderEvent = true,
                Before = ContentPostShaderIds.BeforeOutlines,
            });
    }

    private void OnScannerShutdown(Entity<ActiveScannerComponent> ent, ref ComponentShutdown args)
    {
        if (TerminatingOrDeleted(ent.Comp.ScannedObject) ||
            !TryComp<BeingScannedComponent>(ent.Comp.ScannedObject, out var scanned) || scanned.Scanner != ent.Owner)
            return;

        RemCompDeferred<BeingScannedComponent>(ent.Comp.ScannedObject);
    }

    private void OnState(Entity<ActiveScannerComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!HasComp<SpriteComponent>(ent.Comp.ScannedObject))
            return;

        EnsureComp<BeingScannedComponent>(ent.Comp.ScannedObject).Scanner = ent;
    }

    private float InverseLerp(TimeSpan min, TimeSpan max, TimeSpan value)
    {
        return max <= min ? 1f : (float) Math.Clamp((value - min) / (max - min), 0f, 1f);
    }
}
