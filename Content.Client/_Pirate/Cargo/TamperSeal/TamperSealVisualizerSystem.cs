// SPDX-License-Identifier: MIT
// Starlight fbb8161b. Pirate reserves a layer dynamically as crates often replace inherited layers.
using Content.Shared._Pirate.Cargo.TamperSeal.Components;
using Content.Shared.Atmos.Piping.Unary.Components;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Cargo.TamperSeal;

public sealed partial class TamperSealVisualizerSystem : VisualizerSystem<TamperSealComponent>
{
    [Dependency] private readonly SpriteSystem _sprite = default!;

    protected override void OnAppearanceChange(EntityUid uid, TamperSealComponent seal, ref AppearanceChangeEvent args)
    {
        if (args.Sprite == null)
            return;

        var sprite = (uid, args.Sprite);
        var layer = _sprite.LayerMapReserve(sprite, TamperSealLayers.Sealed);
        var gas = HasComp<GasCanisterComponent>(uid);
        var proto = MetaData(uid).EntityPrototype?.ID ?? string.Empty;
        var state = gas ? "canister_cap_sealed"
            : proto.Contains("Freezer") ? "freezer_ribbon_sealed"
            : proto.Contains("Livestock") ? "livestock_ribbon_sealed"
            : proto.Contains("Toybox") ? "toybox_ribbon_sealed"
            : proto.Contains("Pirate") ? "pirate_ribbon_sealed"
            : "crate_ribbon_sealed";
        _sprite.LayerSetData(sprite, layer, new PrototypeLayerData
        {
            RsiPath = gas ? "_Pirate/Structures/Storage/tamper_seal64.rsi" : "_Pirate/Structures/Storage/tamper_seal32.rsi",
            State = state,
        });
        _sprite.LayerSetColor(sprite, layer, seal.Color);
        _sprite.LayerSetVisible(sprite, layer, seal.AppearsSealed);
    }
}
