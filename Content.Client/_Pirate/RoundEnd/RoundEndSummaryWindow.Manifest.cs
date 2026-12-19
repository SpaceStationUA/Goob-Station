// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Moffstation-style search with the original Pirate player cards.

using System.Linq;
using Content.Shared.GameTicking;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.RoundEnd;

public sealed partial class RoundEndSummaryWindow
{
    private sealed class ManifestRow(PanelContainer panel, RoundEndMessageEvent.RoundEndPlayerInfo info)
    {
        public readonly PanelContainer Panel = panel;
        public readonly string Character = info.PlayerICName ?? string.Empty;
        public readonly string Player = info.PlayerOOCName;
        public readonly string Role = info.PlayerICName != null ? Loc.GetString(info.Role) : Loc.GetString("pirate-manifest-observer");
    }

    private static BoxContainer ManifestControls(List<ManifestRow> rows, ScrollContainer scroll)
    {
        var controls = new BoxContainer();
        var search = new LineEdit { HorizontalExpand = true, PlaceHolder = Loc.GetString("pirate-manifest-find") };
        var sort = new OptionButton();
        sort.AddItem(Loc.GetString("pirate-manifest-original"), 0);
        sort.AddItem(Loc.GetString("pirate-manifest-character"), 1);
        sort.AddItem(Loc.GetString("pirate-manifest-player"), 2);
        sort.AddItem(Loc.GetString("pirate-manifest-role"), 3);
        controls.AddChild(search);
        controls.AddChild(sort);

        search.OnTextChanged += args =>
        {
            var query = args.Text.Trim();
            foreach (var row in rows)
            {
                row.Panel.Visible = row.Character.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                    row.Player.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                                    row.Role.Contains(query, StringComparison.OrdinalIgnoreCase);
            }
            scroll.SetScrollValue(default);
        };
        sort.OnItemSelected += args =>
        {
            sort.SelectId(args.Id);
            IEnumerable<ManifestRow> ordered = args.Id switch
            {
                1 => rows.OrderBy(row => row.Character, StringComparer.CurrentCultureIgnoreCase),
                2 => rows.OrderBy(row => row.Player, StringComparer.CurrentCultureIgnoreCase),
                3 => rows.OrderBy(row => row.Role, StringComparer.CurrentCultureIgnoreCase),
                _ => rows,
            };
            foreach (var row in ordered)
                row.Panel.SetPositionLast();
            scroll.SetScrollValue(default);
        };
        return controls;
    }
}
