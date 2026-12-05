// SPDX-License-Identifier: MIT
// Copyright (c) AndrewFenriz, Codubreku, EmoGarbage404 (space-wizards/space-station-14#45966)

using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom;
using DrawDepthTag = Robust.Shared.GameObjects.DrawDepth;

namespace Content.Shared._Pirate.Buckle;
[RegisterComponent, NetworkedComponent]
public sealed partial class StrapOverlayComponent : Component
{
    [DataField]
    public EntProtoId OverlayPrototype = "StrapOverlayVisual";
    [DataField(required: true)]
    public List<PrototypeLayerData> Layers = new();
    [DataField(customTypeSerializer: typeof(ConstantSerializer<DrawDepthTag>))]
    public int OverlayDrawDepth = (int) DrawDepth.DrawDepth.OverMobs;
}
