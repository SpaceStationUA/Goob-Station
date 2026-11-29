// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.UserInterface.Systems.Ghost.Widgets;
using Robust.Client.Graphics;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Pirate.Arenas;

internal abstract class ArenaScoreboard : PanelContainer
{
    protected ArenaScoreboard()
    {
        MouseFilter = MouseFilterMode.Ignore;
        PanelOverride = new StyleBoxFlat
        {
            BackgroundColor = Color.FromHex("#17202CF2"),
            BorderColor = Color.FromHex("#56657D"),
            BorderThickness = new Thickness(1),
        };
    }

    public static LayoutContainer? FindViewport(IUserInterfaceManager uiManager)
    {
        return uiManager.GetActiveUIWidgetOrNull<GhostGui>()?.Parent as LayoutContainer;
    }

    public void Attach(LayoutContainer viewport)
    {
        viewport.AddChild(this);
        LayoutContainer.SetAnchorPreset(this, LayoutContainer.LayoutPreset.CenterTop);
        LayoutContainer.SetMarginTop(this, 14);
        LayoutContainer.SetMarginBottom(this, 14);
        LayoutContainer.SetGrowHorizontal(this, LayoutContainer.GrowDirection.Both);
    }
}
