// SPDX-License-Identifier: MIT
// Ported from ProjectOmu/OmuStation #2432 (Natch and fish).

using System.Numerics;
using Content.Client._Pirate.Input;
using Content.Client.Resources;
using Content.Shared._Pirate.ArmWrestling;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.ArmWrestling;

public sealed class ArmWrestlingOverlay : ArrowSequenceOverlay
{
    [Dependency] private readonly IPrototypeManager _prototype = default!;

    private const string SmallSheet = "/Textures/_Pirate/Interface/ArmWrestling/keys_small.png";
    private const float HeadMargin = 0.2f;
    private static readonly ProtoId<ShaderPrototype> Unshaded = "unshaded";

    private readonly SharedTransformSystem _transform;
    private readonly SpriteSystem _sprite;
    private readonly ShaderInstance _shader;
    private readonly KeySheet _small;

    public ArmWrestlingOverlay()
    {
        _transform = Entities.System<SharedTransformSystem>();
        _sprite = Entities.System<SpriteSystem>();
        _shader = _prototype.Index(Unshaded).Instance();
        _small = new KeySheet(Resources.GetTexture(SmallSheet), 7, 11, 1);
    }

    public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV | OverlaySpace.ScreenSpace;

    protected override void Draw(in OverlayDrawArgs args)
    {
        var screen = args.Space == OverlaySpace.ScreenSpace;
        if (screen && args.ViewportControl == null)
            return;

        var keys = screen ? Large : _small;
        var unit = screen ? ScreenUnit(UIScale) : 1f / EyeManager.PixelsPerMeter;
        var local = Player.LocalEntity;
        Entities.TryGetComponent(local, out ArmWrestlerComponent? own);
        var eye = args.Viewport.Eye?.Rotation ?? Angle.Zero;
        var bounds = args.WorldAABB.Enlarged(2f);
        var handle = args.DrawingHandle;
        handle.UseShader(_shader);

        using var query = Entities.AllEntityQueryEnumerator<ArmWrestlerComponent, SpriteComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var wrestler, out var sprite, out var xform))
        {
            var mine = uid == local;
            if (mine != screen
                || xform.MapID != args.MapId
                || (!mine && own?.Table == wrestler.Table)
                || !Entities.TryGetComponent(wrestler.Table, out ArmWrestlingTableComponent? table)
                || table.RoundStart is not { } start
                || Timing.CurTime < start)
            {
                continue;
            }

            var world = _transform.GetWorldPosition(xform);
            if (!bounds.Contains(world))
                continue;

            var lift = new Vector2(0f, _sprite.GetLocalBounds((uid, sprite)).Height / 2f + HeadMargin);
            var side = table.Sides[wrestler.Side];
            var sequence = SharedArmWrestlingSystem.Sequence(table);
            var fumble = FumbleAge(uid, side.Fumbles);
            var size = keys.Size(sequence.Length, unit);
            var shake = Shake(fumble, unit);

            Vector2 corner;
            if (screen)
            {
                handle.SetTransform(Matrix3x2.Identity);
                var head = Vector2.Transform(world + (-eye).RotateVec(lift),
                    args.ViewportControl!.GetWorldToScreenMatrix());
                corner = (head + new Vector2(shake - size.X / 2f, -size.Y)).Rounded();
            }
            else
            {
                handle.SetTransform(Matrix3x2.Multiply(Matrix3Helpers.CreateRotation(-eye),
                    Matrix3Helpers.CreateTranslation(world)));
                corner = lift + new Vector2(shake - size.X / 2f, size.Y);
            }

            DrawRow(args, keys, corner, unit, sequence, side.Progress, fumble < 1f);
        }

        handle.UseShader(null);
        handle.SetTransform(Matrix3x2.Identity);
    }
}
