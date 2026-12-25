using System.Numerics;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Bitrunning;

/// <summary>
/// Full-screen glitch transition shown when the local player enters or leaves cyberspace.
/// </summary>
public sealed class PirateCyberspaceOverlay : Overlay
{
    private static readonly ProtoId<ShaderPrototype> ShaderProto = "PirateCyberspaceTransition";

    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly IEntityManager _ent = default!;
    [Dependency] private readonly IPlayerManager _player = default!;

    private readonly ShaderInstance _shader;

    public override bool RequestScreenTexture => true;
    public override OverlaySpace Space => OverlaySpace.WorldSpace;

    public float Progress;
    public bool Returning;

    public PirateCyberspaceOverlay()
    {
        IoCManager.InjectDependencies(this);
        _shader = _proto.Index(ShaderProto).InstanceUnique();
    }

    protected override void DisposeBehavior()
    {
        _shader.Dispose();
        base.DisposeBehavior();
    }

    protected override bool BeforeDraw(in OverlayDrawArgs args)
    {
        var local = _player.LocalEntity;
        if (local == null
            || !_ent.TryGetComponent<EyeComponent>(local, out var eye)
            || args.Viewport.Eye != eye.Eye)
        {
            return false;
        }

        return Progress > 0f && Progress < 1f;
    }

    protected override void Draw(in OverlayDrawArgs args)
    {
        if (ScreenTexture == null)
            return;

        _shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
        _shader.SetParameter("progress", Progress);
        _shader.SetParameter("returning", Returning ? 1f : 0f);

        var handle = args.WorldHandle;
        handle.SetTransform(Matrix3x2.Identity);
        handle.UseShader(_shader);
        handle.DrawRect(args.WorldBounds, Color.White);
        handle.UseShader(null);
    }
}
