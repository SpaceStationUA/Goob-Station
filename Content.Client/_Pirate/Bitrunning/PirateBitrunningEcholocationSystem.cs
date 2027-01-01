// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Goobstation.Common.Traits;
using Content.Shared._Pirate.Bitrunning;
using Robust.Client.Graphics;
using Robust.Client.Player;
using Robust.Shared.Enums;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Bitrunning;

public sealed class PirateBitrunningEcholocationSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlays = default!;
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    private static readonly ProtoId<ShaderPrototype> Echo = "PirateBitrunningEcholocation";
    private EcholocationOverlay? _overlay;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningEcholocationComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<PirateBitrunningEcholocationComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<PirateBitrunningEcholocationComponent, LocalPlayerAttachedEvent>(OnAttached);
        SubscribeLocalEvent<PirateBitrunningEcholocationComponent, LocalPlayerDetachedEvent>(OnDetached);
    }

    public override void Shutdown()
    {
        if (_overlay != null)
            Hide(_overlay.Avatar);

        base.Shutdown();
    }

    private void OnStartup(Entity<PirateBitrunningEcholocationComponent> ent, ref ComponentStartup args)
    {
        if (_players.LocalEntity == ent.Owner)
            Show(ent.Owner);
    }

    private void OnShutdown(Entity<PirateBitrunningEcholocationComponent> ent, ref ComponentShutdown args)
        => Hide(ent.Owner);

    private void OnAttached(Entity<PirateBitrunningEcholocationComponent> ent, ref LocalPlayerAttachedEvent args)
        => Show(ent.Owner);

    private void OnDetached(Entity<PirateBitrunningEcholocationComponent> ent, ref LocalPlayerDetachedEvent args)
        => Hide(ent.Owner);

    private void Show(EntityUid uid)
    {
        if (_overlay == null)
        {
            _overlay = new EcholocationOverlay(EntityManager,
                _prototypes.Index(Echo).InstanceUnique());
            _overlays.AddOverlay(_overlay);
        }
        _overlay.Avatar = uid;
    }

    private void Hide(EntityUid uid)
    {
        if (_overlay?.Avatar != uid)
            return;

        _overlays.RemoveOverlay(_overlay);
        _overlay.Dispose();
        _overlay = null;
    }

    private sealed class EcholocationOverlay(IEntityManager entities, ShaderInstance shader) : Overlay
    {
        public EntityUid Avatar;
        public override bool RequestScreenTexture => true;
        public override OverlaySpace Space => OverlaySpace.WorldSpace;

        protected override void DisposeBehavior()
        {
            shader.Dispose();
            base.DisposeBehavior();
        }

        protected override bool BeforeDraw(in OverlayDrawArgs args)
            => entities.TryGetComponent<EyeComponent>(Avatar, out var eye) && args.Viewport.Eye == eye.Eye;

        protected override void Draw(in OverlayDrawArgs args)
        {
            if (ScreenTexture == null)
                return;

            shader.SetParameter("SCREEN_TEXTURE", ScreenTexture);
            shader.SetParameter("viewSize", args.WorldBounds.Box.Size);
            shader.SetParameter("hearing", entities.HasComponent<DeafComponent>(Avatar) ? 0f : 1f);
            var handle = args.WorldHandle;
            handle.SetTransform(Matrix3x2.Identity);
            handle.UseShader(shader);
            handle.DrawRect(args.WorldBounds, Color.White);
            handle.UseShader(null);
        }
    }
}
