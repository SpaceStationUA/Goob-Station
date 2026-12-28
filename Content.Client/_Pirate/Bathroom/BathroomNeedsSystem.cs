// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.Alerts;
using Content.Shared._Pirate.Bathroom;
using Robust.Client.GameObjects;
using Robust.Client.Graphics;

namespace Content.Client._Pirate.Bathroom;

/// <summary>
/// Draws both needs as two bars at the sides of a single alert icon.
/// </summary>
public sealed partial class BathroomNeedsSystem : SharedBathroomNeedsSystem
{
    // In pixels of a 32x32 icon.
    private const float BarWidth = 2f;
    private const float BarHeight = 26f;
    private const float BarBorder = 1f;
    private const float BarOffset = 13f;
    private const float PixelsPerMeter = EyeManager.PixelsPerMeter;

    private static readonly Color BackColor = Color.FromHex("#1b1b22");
    private static readonly Color BladderColor = Color.FromHex("#e6d24a");
    private static readonly Color BowelColor = Color.FromHex("#b5763c");
    private static readonly Color StrongColor = Color.FromHex("#e0402f");

    [Dependency] private SpriteSystem _sprite = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<BathroomNeedsComponent, UpdateAlertSpriteEvent>(OnUpdateAlert);
        SubscribeLocalEvent<BathroomNeedsComponent, GetAlertDescriptionEvent>(OnGetDescription);
    }

    private void OnUpdateAlert(Entity<BathroomNeedsComponent> ent, ref UpdateAlertSpriteEvent args)
    {
        if (args.Alert.ID != ent.Comp.Alert)
            return;

        Entity<SpriteComponent?> view = (args.SpriteViewEnt.Owner, args.SpriteViewEnt.Comp);
        var strong = ent.Comp.StrongThreshold;
        DrawBar(view, BathroomAlertLayers.BladderBack, BathroomAlertLayers.BladderFill, -BarOffset, ent.Comp.Bladder,
            ent.Comp.Bladder >= strong ? StrongColor : BladderColor);
        DrawBar(view, BathroomAlertLayers.BowelBack, BathroomAlertLayers.BowelFill, BarOffset, ent.Comp.Bowel,
            ent.Comp.Bowel >= strong ? StrongColor : BowelColor);
    }

    private void DrawBar(Entity<SpriteComponent?> view, BathroomAlertLayers back, BathroomAlertLayers fill, float x, float value, Color color)
    {
        DrawRect(view, back, new Vector2(x, 0), new Vector2(BarWidth, BarHeight) + new Vector2(BarBorder * 2), BackColor);

        // Whole pixels only: the engine logs an error for layers scaled down to almost nothing.
        var height = MathF.Round(BarHeight * value / BathroomNeedsComponent.Max);
        _sprite.LayerSetVisible(view, fill, height > 0);
        if (height > 0)
            DrawRect(view, fill, new Vector2(x, (height - BarHeight) / 2), new Vector2(BarWidth, height), color);
    }

    private void DrawRect(Entity<SpriteComponent?> view, BathroomAlertLayers layer, Vector2 center, Vector2 size, Color color)
    {
        var texture = Texture.White;
        _sprite.LayerSetTexture(view, layer, texture);
        _sprite.LayerSetScale(view, layer, size / texture.Size);
        _sprite.LayerSetOffset(view, layer, center / PixelsPerMeter);
        _sprite.LayerSetColor(view, layer, color);
    }

    private void OnGetDescription(Entity<BathroomNeedsComponent> ent, ref GetAlertDescriptionEvent args)
    {
        if (args.Alert.ID != ent.Comp.Alert)
            return;

        args.Description += "\n" + Loc.GetString("alerts-pirate-bathroom-levels",
            ("bladder", (int) ent.Comp.Bladder),
            ("bowel", (int) ent.Comp.Bowel));
    }
}
