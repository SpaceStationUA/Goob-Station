// Ported from ss14Starlight/space-station-14 (StationRadio, 4529f6e).
using Content.Shared._Pirate.StationRadio;
using Content.Shared._Pirate.StationRadio.Components;
using Content.Shared._Pirate.StationRadio.Systems;
using Content.Shared.Power;
using Robust.Client.GameObjects;

namespace Content.Client._Pirate.StationRadio.Systems;

public sealed class VinylPlayerSystem : SharedVinylPlayerSystem
{
}

public sealed class VinylPlayerVisualizerSystem : VisualizerSystem<VinylPlayerComponent>
{
    protected override void OnAppearanceChange(EntityUid uid, VinylPlayerComponent component, ref AppearanceChangeEvent args)
    {
        if (args.Sprite is not { } sprite)
            return;

        Entity<SpriteComponent?> ent = (uid, sprite);
        AppearanceSystem.TryGetData<bool>(uid, VinylPlayerVisuals.Disc, out var hasDisc, args.Component);

        if (SpriteSystem.LayerMapTryGet(ent, VinylPlayerVisualLayers.Disc, out var discLayer, false))
            SpriteSystem.LayerSetVisible(ent, discLayer, hasDisc);

        if (SpriteSystem.LayerMapTryGet(ent, VinylPlayerVisualLayers.Label, out var labelLayer, false))
        {
            SpriteSystem.LayerSetVisible(ent, labelLayer, hasDisc);
            if (AppearanceSystem.TryGetData<Color>(uid, VinylPlayerVisuals.LabelColor, out var color, args.Component))
                SpriteSystem.LayerSetColor(ent, labelLayer, color);
        }

        AppearanceSystem.TryGetData<int>(uid, VinylPlayerVisuals.SlotMask, out var slotMask, args.Component);
        for (var i = 0; i < component.Slots.Length; i++)
        {
            if (SpriteSystem.LayerMapTryGet(ent, $"slot{i}", out var slotLayer, false))
                SpriteSystem.LayerSetVisible(ent, slotLayer, (slotMask & (1 << i)) != 0);
        }

        if (SpriteSystem.LayerMapTryGet(ent, VinylPlayerVisualLayers.Display, out var displayLayer, false))
        {
            AppearanceSystem.TryGetData<bool>(uid, PowerDeviceVisuals.Powered, out var powered, args.Component);
            var state = hasDisc ? component.DisplayState : component.DisplayEmptyState;
            SpriteSystem.LayerSetVisible(ent, displayLayer, powered && state != null);
            if (state != null)
                SpriteSystem.LayerSetRsiState(ent, displayLayer, state);
        }
    }
}
