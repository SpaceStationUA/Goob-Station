// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Clothing.Components;
using Content.Shared.Clothing.EntitySystems;
using Content.Shared.Item;
using Robust.Client.GameObjects;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Bitrunning;

public sealed class PirateBitrunnerProfileVisualSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypes = default!;
    [Dependency] private readonly ClothingSystem _clothing = default!;
    [Dependency] private readonly SpriteSystem _sprites = default!;
    [Dependency] private readonly SharedItemSystem _items = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunnerProfileVisualComponent, AfterAutoHandleStateEvent>(OnState);
    }

    private void OnState(Entity<PirateBitrunnerProfileVisualComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        if (!_prototypes.Resolve(ent.Comp.Clothing, out EntityPrototype? proto))
            return;

        var factory = EntityManager.ComponentFactory;
        if (TryComp<SpriteComponent>(ent, out var sprite) && proto.TryComp(out SpriteComponent? other, factory))
            _sprites.CopySprite((EntityUid.Invalid, other), (ent.Owner, sprite));

        if (TryComp<ItemComponent>(ent, out var item) && proto.TryComp(out ItemComponent? otherItem, factory))
            _items.CopyVisuals(ent, otherItem, item);

        if (TryComp<ClothingComponent>(ent, out var worn) && proto.TryComp(out ClothingComponent? clothing, factory))
            _clothing.CopyVisuals(ent, clothing, worn);
    }
}
