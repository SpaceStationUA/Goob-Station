using System.Numerics;
using Robust.Client.Animations;
using Robust.Shared.Animations;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;
using Content.Shared._Pirate.Appearance;
using Robust.Client.GameObjects;

namespace Content.Client._Pirate.Appearance;

public sealed partial class CopySpriteAppearanceSystem : EntitySystem
{
    [Dependency] private SpriteSystem _sprite = default!;

    [Dependency] private AnimationPlayerSystem _animation = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<CopySpriteAppearanceComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<CopySpriteAppearanceComponent, AppearanceChangeEvent>(OnAppearanceChange);
    }

    private void OnStartup(Entity<CopySpriteAppearanceComponent> ent, ref ComponentStartup args)
    {
        var animation = new Animation
        {
            Length = TimeSpan.FromSeconds(3),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Offset),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(new Vector2(0f, 0.6f), 0f),
                        new AnimationTrackProperty.KeyFrame(new Vector2(0f, 0.9f), 0.3f),
                    },
                },
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(SpriteComponent),
                    Property = nameof(SpriteComponent.Color),
                    InterpolationMode = AnimationInterpolationMode.Linear,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(Color.White.WithAlpha(0f), 0f),
                        new AnimationTrackProperty.KeyFrame(Color.White, 0.3f),
                    },
                },
            },
        };
        _animation.Play(ent.Owner, animation, "hostage");
    }

    private void OnAppearanceChange(Entity<CopySpriteAppearanceComponent> entity, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is null)
            return;

        if (args.TryGetData<NetEntity>(CopySpriteAppearance.NetEntity, out var netEntity))
        {
            var source = GetEntity(netEntity);

            if (!TryComp<SpriteComponent>(source, out var sourceSprite))
                return;

            _sprite.CopySprite((source, sourceSprite), (entity, args.Sprite));
            _sprite.SetVisible((entity.Owner, args.Sprite), true);
            _sprite.SetOffset((entity.Owner, args.Sprite), new Vector2(0f, 0.9f));
            _sprite.SetDrawDepth((entity.Owner, args.Sprite), (int) DrawDepth.Effects);
        }

        if (args.TryGetData<bool>(CopySpriteAppearance.NoRot, out var noRot))
            args.Sprite.NoRotation = noRot;
    }
}
