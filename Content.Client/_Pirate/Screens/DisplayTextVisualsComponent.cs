// SPDX-License-Identifier: AGPL-3.0-only

using System.Numerics;
using System.Threading;
using Content.Shared._Pirate.Screens;
using Robust.Client.Animations;
using Robust.Client.Graphics;

namespace Content.Client._Pirate.Screens;

[RegisterComponent]
[Access(typeof(DisplayTextVisualsSystem), typeof(DisplayTextRenderingOverlay))]
public sealed partial class DisplayTextVisualsComponent : Component
{
    [DataField(required: true)]
    public List<DisplayTextVisualsRow> Rows = new();

    [DataField]
    public TimeSpan MarqueeRate = TimeSpan.FromSeconds(0.045f);

    [DataField]
    public int MarqueeWidth = 24;

    public Animation? Animation;

    public CancellationTokenSource? Token;
}

[DataDefinition]
public sealed partial class DisplayTextVisualsRow
{
    public IRenderTexture? Texture;

    [DataField]
    public string Text = string.Empty;

    [DataField]
    public Vector2 Offset;

    [DataField(required: true)]
    public Enum Layer = StatusDisplayLayers.Line1;
}
