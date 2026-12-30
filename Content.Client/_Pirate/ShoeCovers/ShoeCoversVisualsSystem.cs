// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Clothing;
using Content.Client.Items.Systems;
using Content.Pirate.Shared.ShoeCovers.Components;
using Content.Shared.Clothing;
using Content.Shared.Hands;
using Content.Shared.Hands.Components;
using Content.Shared.Item;
using Robust.Client.GameObjects;

namespace Content.Client._Pirate.ShoeCovers;

public sealed class ShoeCoversVisualsSystem : EntitySystem
{
    private const string LayerKey = "shoe-covers";
    [Dependency] private SpriteSystem _sprite = default!;
    [Dependency] private SharedItemSystem _item = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<WrappedShoesComponent, ComponentStartup>(OnStartup);

        SubscribeLocalEvent<WrappedShoesComponent, AfterAutoHandleStateEvent>(OnState);
        SubscribeLocalEvent<WrappedShoesComponent, ComponentShutdown>(OnShutdown);

        SubscribeLocalEvent<WrappedShoesComponent, GetEquipmentVisualsEvent>(OnWorn, after: [typeof(ClientClothingSystem)]);
        SubscribeLocalEvent<WrappedShoesComponent, GetInhandVisualsEvent>(OnHeld, after: [typeof(ItemSystem)]);
    }

    private void OnStartup(Entity<WrappedShoesComponent> ent, ref ComponentStartup args) => Show(ent);

    private void OnState(Entity<WrappedShoesComponent> ent, ref AfterAutoHandleStateEvent args) => Show(ent);

    private void Show(Entity<WrappedShoesComponent> ent)
    {
        if (ent.Comp.OverlaySprite.Length == 0 || !TryComp<SpriteComponent>(ent, out var sprite))
            return;

        var layer = _sprite.LayerMapReserve((ent.Owner, sprite), LayerKey);
        _sprite.LayerSetData((ent.Owner, sprite), layer, Layer(ent.Comp, "icon"));

        _item.VisualsChanged(ent.Owner);
    }

    private void OnShutdown(Entity<WrappedShoesComponent> ent, ref ComponentShutdown args)
    {

        if (TerminatingOrDeleted(ent.Owner))
            return;

        if (TryComp<SpriteComponent>(ent, out var sprite))
            _sprite.RemoveLayer((ent.Owner, sprite), LayerKey, logMissing: false);

        _item.VisualsChanged(ent.Owner);
    }

    private void OnWorn(Entity<WrappedShoesComponent> ent, ref GetEquipmentVisualsEvent args)
    {

        if (args.Slot == "shoes" && CanDraw(ent.Comp))
            args.Layers.Add((LayerKey, Layer(ent.Comp, "equipped-FEET")));
    }

    private void OnHeld(Entity<WrappedShoesComponent> ent, ref GetInhandVisualsEvent args)
    {
        if (!CanDraw(ent.Comp) || args.Location is not (HandLocation.Left or HandLocation.Right))
            return;

        var state = args.Location == HandLocation.Left ? "inhand-left" : "inhand-right";
        args.Layers.Add(($"{LayerKey}-{state}", Layer(ent.Comp, state)));
    }

    private static bool CanDraw(WrappedShoesComponent comp)
        => comp.OverlaySprite.Length > 0 && comp.LifeStage < ComponentLifeStage.Stopping;

    private static PrototypeLayerData Layer(WrappedShoesComponent comp, string state)
        => new() { RsiPath = comp.OverlaySprite, State = state };
}
