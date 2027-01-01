using Robust.Client.GameObjects;
using Robust.Shared.Map;

namespace Content.Goobstation.UIKit.UserInterface;

[ByRefEvent]
public readonly record struct ButtonTagPressedEvent(string Id, NetEntity User, NetCoordinates Coords);

// Pirate: a copied chat sprite can still share textures owned by a component on the original.
[ByRefEvent]
public record struct CollectInlineSpriteLayersEvent(SpriteComponent Snapshot)
{
    public List<(IComponent Owner, SpriteComponent.Layer Layer)>? TemporaryLayers;
}
