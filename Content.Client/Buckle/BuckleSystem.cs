// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Rotation;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Rotation;
using Robust.Client.GameObjects;

namespace Content.Client.Buckle;

internal sealed class BuckleSystem : SharedBuckleSystem
{
    [Dependency] private readonly RotationVisualizerSystem _rotationVisualizerSystem = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BuckleComponent, AppearanceChangeEvent>(OnAppearanceChange);
        SubscribeLocalEvent<BuckleComponent, BuckledEvent>(OnBuckledEvent);
        SubscribeLocalEvent<BuckleComponent, UnbuckledEvent>(OnUnbuckledEvent);
        SubscribeLocalEvent<BuckleComponent, ComponentRemove>(OnBuckleRemove);
        SubscribeLocalEvent<BuckleComponent, AfterAutoHandleStateEvent>(OnAfterBuckleState);
        SubscribeLocalEvent<BuckleComponent, AttemptMobCollideEvent>(OnMobCollide);
    }

    private void OnMobCollide(Entity<BuckleComponent> ent, ref AttemptMobCollideEvent args)
    {
        if (ent.Comp.Buckled)
        {
            args.Cancelled = true;
        }
    }

    // Pirate: buckle overlays - draw-depth handlers moved to StrapOverlaySystem.

    private void OnBuckledEvent(Entity<BuckleComponent> ent, ref BuckledEvent args)
    {
        var strapComp = args.Strap.Comp;

        if (!TryComp<SpriteComponent>(ent.Owner, out var buckledSprite))
            return;

        // Goobstation - Start
        if (strapComp.SetVisible)
        {
            // Pirate: predicted buckles can run more than once; keep the real pre-hide value.
            ent.Comp.OriginalVisible ??= buckledSprite.Visible;
            _sprite.SetVisible((ent.Owner, buckledSprite), false);
        }
        // Goobstation - end
    }

    private void OnUnbuckledEvent(Entity<BuckleComponent> ent, ref UnbuckledEvent args)
    {
        if (!TryComp<SpriteComponent>(ent.Owner, out var buckledSprite))
            return;

        if (args.Strap.Comp.SetVisible)
            RestoreHiddenSprite(ent, buckledSprite);
    }

    private void OnBuckleRemove(Entity<BuckleComponent> ent, ref ComponentRemove args)
    {
        RestoreHiddenSprite(ent);
    }

    private void OnAfterBuckleState(Entity<BuckleComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (ent.Comp.Buckled)
            return;

        RestoreHiddenSprite(ent);
    }

    private void RestoreHiddenSprite(Entity<BuckleComponent> ent, SpriteComponent? sprite = null)
    {
        if (ent.Comp.OriginalVisible is not { } originalVisible)
            return;

        if (!Resolve(ent.Owner, ref sprite, false))
            return;

        _sprite.SetVisible((ent.Owner, sprite), originalVisible);
        ent.Comp.OriginalVisible = null;
    }

    private void OnAppearanceChange(EntityUid uid, BuckleComponent component, ref AppearanceChangeEvent args)
    {
        if (!TryComp<RotationVisualsComponent>(uid, out var rotVisuals))
            return;

        if (!Appearance.TryGetData<bool>(uid, BuckleVisuals.Buckled, out var buckled, args.Component) ||
            !buckled ||
            args.Sprite == null)
        {
            _rotationVisualizerSystem.SetHorizontalAngle((uid, rotVisuals), rotVisuals.DefaultRotation);
            return;
        }

        // Animate strapping yourself to something at a given angle
        // TODO: Dump this when buckle is better
        _rotationVisualizerSystem.AnimateSpriteRotation(uid, args.Sprite, rotVisuals.HorizontalRotation, 0.125f);
    }
}
