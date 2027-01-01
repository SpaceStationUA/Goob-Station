using Content.Client.IconSmoothing;
using Content.Shared._Pirate.SprayableWall;
using Content.Shared.SprayPainter.Prototypes;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.SprayableWall;

public sealed class SprayableWallVisualizerSystem : VisualizerSystem<SprayableWallComponent>
{
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly IComponentFactory _componentFactory = default!;
    [Dependency] private readonly IconSmoothSystem _iconSmooth = default!;

    protected override void OnAppearanceChange(EntityUid uid,
        SprayableWallComponent comp,
        ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null ||
            !AppearanceSystem.TryGetData<string>(uid, PaintableVisuals.Prototype, out var prototype, args.Component) ||
            !_prototypeManager.Resolve(prototype, out var proto))
            return;

        var preview = Spawn(prototype);
        SpriteSystem.CopySprite(preview, uid);
        QueueDel(preview);

        if (!TryComp<IconSmoothComponent>(uid, out var smooth))
            return;

        smooth.Enabled = proto.TryGetComponent(out IconSmoothComponent? style, _componentFactory) && style.Enabled;
        if (style != null)
        {
            smooth.StateBase = style.StateBase;
            smooth.Mode = style.Mode;
            smooth.Shader = style.Shader;
        }

        _iconSmooth.DirtyNeighbours(uid);
    }
}
