// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared._Pirate.Bitrunning;
using Robust.Client.Graphics;
using Robust.Shared.Enums;
using Robust.Shared.Timing;
using Effect = Content.Shared._Pirate.Bitrunning.PirateBitrunningBossEffect;

namespace Content.Client._Pirate.Bitrunning;

public sealed class PirateBitrunningBossOverlaySystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private static readonly TimeSpan Flash = TimeSpan.FromSeconds(0.15);
    private WarningOverlay? _overlay;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeNetworkEvent<PirateBitrunningBossAttackEvent>(OnAttack);
    }

    public override void Shutdown()
    {
        Hide();
        base.Shutdown();
    }

    private void OnAttack(PirateBitrunningBossAttackEvent args)
    {
        if (!TryGetEntity(args.Grid, out var grid))
            return;

        if (args.Warnings.Length == 0)
        {
            if (_overlay?.Grid == grid)
                Hide();

            return;
        }

        if (_overlay == null)
        {
            _overlay = new WarningOverlay(EntityManager, _timing, _transform);
            _overlays.AddOverlay(_overlay);
        }

        _overlay.Grid = grid.Value;
        _overlay.Warnings = args.Warnings;
        _overlay.Expires = TimeSpan.Zero;
        foreach (var warning in args.Warnings)
        {
            if (warning.Impact + Flash > _overlay.Expires)
                _overlay.Expires = warning.Impact + Flash;
        }
    }

    public override void FrameUpdate(float frameTime)
    {
        base.FrameUpdate(frameTime);
        if (_overlay != null && (_timing.CurTime > _overlay.Expires || !Exists(_overlay.Grid)))
            Hide();
    }

    private void Hide()
    {
        if (_overlay == null)
            return;

        _overlays.RemoveOverlay(_overlay);
        _overlay = null;
    }

    private sealed class WarningOverlay(IEntityManager entities, IGameTiming timing, SharedTransformSystem transform) : Overlay
    {
        public EntityUid Grid;
        public TimeSpan Expires;
        public PirateBitrunningBossWarning[] Warnings = [];

        public override OverlaySpace Space => OverlaySpace.WorldSpaceBelowFOV;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (!entities.TryGetComponent<TransformComponent>(Grid, out var grid) || grid.MapID != args.MapId)
                return;

            var now = timing.CurTime;
            var handle = args.WorldHandle;
            handle.SetTransform(transform.GetWorldMatrix(grid));
            foreach (var warning in Warnings)
            {
                if (now < warning.Start || now > warning.Impact + Flash)
                    continue;

                var color = warning.Effect switch
                {
                    Effect.Fire or Effect.Lava => Color.OrangeRed,
                    Effect.Kinetic => Color.DeepSkyBlue,
                    Effect.Saw or Effect.Charge => Color.Red,
                    Effect.Blood => Color.Crimson,
                    Effect.DeathBolt => Color.Gold,
                    Effect.Blast => Color.Violet,
                    _ => Color.Cyan,
                };

                var hit = now >= warning.Impact;
                var progress = (float) ((now - warning.Start) / (warning.Impact - warning.Start));
                var fill = color.WithAlpha(hit ? 0.75f : 0.18f + 0.32f * progress);
                var size = new Vector2(hit ? 1 : 0.16f + 0.8f * progress);
                // Clyde flushes its current batch when switching between filled quads and lines.
                var offset = new Vector2(0.5f);
                var background = new Vector2(0.96f);
                foreach (var tile in warning.Tiles)
                    handle.DrawRect(Box2.CenteredAround((Vector2) tile + offset, background), fill);

                var outline = hit ? Color.White : color;
                foreach (var tile in warning.Tiles)
                    handle.DrawRect(Box2.CenteredAround((Vector2) tile + offset, size), outline, false);
            }

            handle.SetTransform(Matrix3x2.Identity);
        }
    }
}
