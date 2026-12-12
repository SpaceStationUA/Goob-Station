// SPDX-License-Identifier: AGPL-3.0-only

using Robust.Client.GameObjects;
using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.Client._Pirate.Screens;

public sealed class DisplayTextVisualsSystem : EntitySystem
{
    [Dependency] private readonly IOverlayManager _overlay = default!;
    [Dependency] private readonly IResourceCache _resource = default!;
    [Dependency] private readonly SpriteSystem _sprite = default!;
    [Dependency] private readonly AnimationPlayerSystem _animationPlayer = default!;

    private DisplayTextRenderingOverlay _textRendering = default!;

    private Font _font = default!;

    public override void Initialize()
    {
        base.Initialize();

        _textRendering = new(_sprite, _animationPlayer);
        _overlay.AddOverlay(_textRendering);
        // Pirate: Delta-V's TinyUnicode lacks Cyrillic glyphs.
        _font = new VectorFont(_resource.GetResource<FontResource>("/Fonts/_Pirate/Tiny5-Regular.ttf"), 6);

        SubscribeLocalEvent<DisplayTextVisualsComponent, ComponentInit>(OnComponentInit);
        SubscribeLocalEvent<DisplayTextVisualsComponent, ComponentShutdown>(OnComponentShutdown);

        SubscribeLocalEvent<DisplayTextVisualsComponent, AnimationCompletedEvent>(OnAnimationComplete);
    }

    public override void Shutdown()
    {
        _overlay.RemoveOverlay(_textRendering);
        base.Shutdown();
    }

    private void OnComponentInit(Entity<DisplayTextVisualsComponent> ent, ref ComponentInit args)
    {
        ent.Comp.Token = _textRendering.QueueRender(ent, _font);
    }

    private void OnComponentShutdown(Entity<DisplayTextVisualsComponent> ent, ref ComponentShutdown args)
    {
        foreach (var row in ent.Comp.Rows)
        {
            row.Texture?.Dispose();
        }
        ent.Comp.Token?.Cancel();
        ent.Comp.Token?.Dispose();
    }

    private void OnAnimationComplete(Entity<DisplayTextVisualsComponent> ent, ref AnimationCompletedEvent args)
    {
        if (args.Key != DisplayTextRenderingOverlay.MarqueeKey || !args.Finished || ent.Comp.Animation is not { } animation)
            return;

        _animationPlayer.Play(ent.Owner, animation, DisplayTextRenderingOverlay.MarqueeKey);
    }

    public void SetText(Entity<DisplayTextVisualsComponent?> ent, params string[] rows)
    {
        if (!Resolve(ent, ref ent.Comp))
            return;

        var changed = false;
        var count = Math.Min(rows.Length, ent.Comp.Rows.Count);
        for (var i = 0; i < count; i++)
        {
            if (ent.Comp.Rows[i].Text == rows[i])
                continue;
            changed = true;
            ent.Comp.Rows[i].Text = rows[i];
        }

        if (!changed)
            return;

        ent.Comp.Token?.Cancel();
        ent.Comp.Token?.Dispose();
        ent.Comp.Token = _textRendering.QueueRender((ent, ent.Comp), _font);
    }
}
