// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Client.Graphics;
using Robust.Client.ResourceManagement;

namespace Content.Client._Pirate.ArenaConsole.UI;

public static class OsStyle
{
    public const string FontPath = "/Fonts/NotoSans/NotoSans-Regular.ttf";
    public const string FontBoldPath = "/Fonts/NotoSans/NotoSans-Bold.ttf";
    public static readonly Color WindowBorder = Color.FromHex("#363a41");
    public static readonly Color Panel = Color.FromHex("#191b1f");
    public static readonly Color PanelLight = Color.FromHex("#25282d");

    public static readonly Color Text = Color.FromHex("#ccd4dd");
    public static readonly Color TextDim = Color.FromHex("#7c8896");
    public static readonly Color TextBright = Color.FromHex("#eaf0f6");

    public static readonly Color Good = Color.FromHex("#7ad17a");

    public static Font CreateFont(IResourceCache cache, int size)
    {
        return new VectorFont(cache.GetResource<FontResource>(FontPath), size);
    }

    public static Font CreateBoldFont(IResourceCache cache, int size)
    {
        return new VectorFont(cache.GetResource<FontResource>(FontBoldPath), size);
    }

    public static Color Mix(Color from, Color to, float amount)
    {
        return Color.InterpolateBetween(from, to, Math.Clamp(amount, 0f, 1f));
    }
}
