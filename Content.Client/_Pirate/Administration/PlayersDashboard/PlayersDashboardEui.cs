// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Eui;
using Content.Shared._Pirate.Administration.PlayersDashboard;
using Content.Shared.Eui;
using JetBrains.Annotations;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.CustomControls;

namespace Content.Client._Pirate.Administration.PlayersDashboard;

[UsedImplicitly]
public sealed class PlayersDashboardEui : BaseEui
{
    private readonly DefaultWindow _window = new()
    {
        Title = Loc.GetString("pirate-admin-dashboard"),
        MinSize = new(310, 270),
    };
    private readonly Label _counts = new() { Margin = new Thickness(12) };

    public PlayersDashboardEui()
    {
        _window.Contents.AddChild(_counts);
        _window.OnClose += OnClose;
    }

    public override void Opened() => _window.OpenCentered();

    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.Close();
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not PlayersDashboardState counts)
            return;

        var other = counts.Total - counts.Queue - counts.Lobby - counts.Playing - counts.Ghosts - counts.AdminGhosts;
        _counts.Text = Loc.GetString("pirate-admin-population",
            ("total", counts.Total), ("queue", counts.Queue), ("lobby", counts.Lobby),
            ("playing", counts.Playing), ("ghosts", counts.Ghosts), ("adminGhosts", counts.AdminGhosts),
            ("other", Math.Max(0, other)), ("admins", counts.Admins));
    }
}
