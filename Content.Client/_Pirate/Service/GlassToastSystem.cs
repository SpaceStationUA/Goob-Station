// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.Service;
using Robust.Client.Animations;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Animations;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Map;
using Robust.Shared.Spawners;
using DrawDepth = Content.Shared.DrawDepth.DrawDepth;

namespace Content.Client._Pirate.Service;

public sealed class GlassToastSystem : EntitySystem
{
    [Dependency] private readonly AnimationPlayerSystem _animation = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly IEyeManager _eye = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly SoundSpecifier Clink = new SoundPathSpecifier("/Audio/_DEN/Effects/crystaltap2.ogg");

    public override void Initialize()
    {
        SubscribeNetworkEvent<GlassToastEvent>(OnToast);
    }

    private void OnToast(GlassToastEvent ev)
    {
        var user = GetEntity(ev.User);
        var target = GetEntity(ev.Target);
        if (!TryComp(user, out TransformComponent? from) || !TryComp(target, out TransformComponent? to) ||
            from.MapID != to.MapID || !from.ParentUid.IsValid())
            return;

        var parent = from.ParentUid;
        var start = from.LocalPosition;
        var end = _transform.ToCoordinates(parent, _transform.GetMapCoordinates(to)).Position;
        var rotation = -(_transform.GetWorldRotation(parent) + _eye.CurrentEye.Rotation);
        var up = rotation.RotateVec(Vector2.UnitY);
        var right = rotation.RotateVec(Vector2.UnitX);
        var side = Vector2.Dot(end - start, right) < 0 ? -right : right;
        var center = (start + end) * 0.5f + up * 0.64f;

        if (ev.OtherGlass is not { } other)
        {
            Animate(GetEntity(ev.Glass), parent, start, start + up * 0.65f + side * 0.22f, rotation, false);
            return;
        }

        Animate(GetEntity(ev.Glass), parent, start, center - side * 0.14f, rotation, true);
        Animate(GetEntity(other), parent, end, center + side * 0.14f, rotation, false);
    }

    // Copy the actual drink (including its fill and garnish) without touching the held item.
    private void Animate(EntityUid glass, EntityUid parent, Vector2 start, Vector2 peak, Angle rotation, bool sound)
    {
        if (!TryComp<SpriteComponent>(glass, out var original))
            return;

        var clone = SpawnAttachedTo("clientsideclone", new EntityCoordinates(parent, start));
        var sprite = Comp<SpriteComponent>(clone);
        _sprite.CopySprite((glass, original), (clone, sprite));
        _sprite.SetVisible((clone, sprite), true);
        _sprite.SetDrawDepth((clone, sprite), (int) DrawDepth.OverMobs);
        _transform.SetLocalRotationNoLerp(clone, rotation);
        EnsureComp<TimedDespawnComponent>(clone).Lifetime = 0.75f;

        const float lift = 0.25f;
        var animation = new Animation
        {
            Length = TimeSpan.FromSeconds(0.75),
            AnimationTracks =
            {
                new AnimationTrackComponentProperty
                {
                    ComponentType = typeof(TransformComponent),
                    Property = nameof(TransformComponent.LocalPosition),
                    InterpolationMode = AnimationInterpolationMode.Cubic,
                    KeyFrames =
                    {
                        new AnimationTrackProperty.KeyFrame(start, 0f),
                        new AnimationTrackProperty.KeyFrame(peak, lift),
                        new AnimationTrackProperty.KeyFrame(peak, 0.2f),
                        new AnimationTrackProperty.KeyFrame(start, 0.3f),
                    },
                },
            },
        };

        if (sound)
        {
            animation.AnimationTracks.Add(new AnimationTrackPlaySound
            {
                KeyFrames = { new AnimationTrackPlaySound.KeyFrame(_audio.ResolveSound(Clink), lift) },
            });
        }

        _animation.Play(clone, animation, "glass-toast");
    }
}
