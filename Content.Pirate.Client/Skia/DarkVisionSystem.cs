// SPDX-FileCopyrightText: 2026 TehFlaminTaco, Delta-V contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Content.Pirate.Shared.Skia;
using Robust.Client.Graphics;
using Robust.Shared.Player;

namespace Content.Pirate.Client.Skia;

public sealed class DarkVisionSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlayMan = default!;
    [Dependency] private readonly ISharedPlayerManager _playerMan = default!;

    private DarkVisionOverlay _overlay = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<DarkVisionComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<DarkVisionComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<DarkVisionComponent, LocalPlayerAttachedEvent>(OnPlayerAttached);
        SubscribeLocalEvent<DarkVisionComponent, LocalPlayerDetachedEvent>(OnPlayerDetached);

        _overlay = new();
    }

    public override void Shutdown()
    {
        _overlayMan.RemoveOverlay(_overlay);
        _overlay.Dispose();
        base.Shutdown();
    }

    private void OnInit(Entity<DarkVisionComponent> ent, ref ComponentInit args)
    {
        if (ent.Owner == _playerMan.LocalEntity)
            EnableOverlay(ent.Comp);
    }

    private void OnShutdown(Entity<DarkVisionComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Owner == _playerMan.LocalEntity)
            _overlayMan.RemoveOverlay(_overlay);
    }

    private void OnPlayerAttached(Entity<DarkVisionComponent> ent, ref LocalPlayerAttachedEvent args)
    {
        EnableOverlay(ent.Comp);
    }

    private void OnPlayerDetached(Entity<DarkVisionComponent> ent, ref LocalPlayerDetachedEvent args)
    {
        _overlayMan.RemoveOverlay(_overlay);
    }

    private void EnableOverlay(DarkVisionComponent comp)
    {
        _overlay.LightFloor = comp.LightFloor;
        _overlay.LightGain = comp.LightGain;
        _overlay.LightExp = comp.LightExp;
        if (!_overlayMan.HasOverlay<DarkVisionOverlay>())
            _overlayMan.AddOverlay(_overlay);
    }
}
