// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Client.Administration.Managers;
using Content.Client.Administration.Systems;
using Content.Client.Stylesheets;
using Content.Shared.Administration;
using Content.Shared.Mind;
using Content.Shared.Roles;
using JetBrains.Annotations;
using Robust.Client.Console;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Client.UserInterface.RichText;
using Robust.Shared.Input;
using Robust.Shared.Network;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Administration.Bwoink;

/// <summary>
/// Quick Info (WizDen #44319). Accept only body and user IDs, never console commands
/// from chat. Use the same permission-filtered player data as the F7 player list.
/// </summary>
[UsedImplicitly]
public sealed class AHelpInfoTag : IMarkupTagHandler
{
    [Dependency] private IClientAdminManager _admins = default!;
    [Dependency] private IClientConsoleHost _console = default!;
    [Dependency] private IEntityManager _entities = default!;
    [Dependency] private IPrototypeManager _prototypes = default!;

    public string Name => "ahelpinfo";

    private bool CanRead => _admins.HasFlag(AdminFlags.Admin) && _admins.HasFlag(AdminFlags.Adminhelp);

    public bool TryCreateControl(MarkupNode node, [NotNullWhen(true)] out Control? control)
    {
        control = null;
        if (!CanRead || !node.Value.TryGetString(out var targets))
            return false;

        var link = new Label
        {
            Text = Loc.GetString("pirate-ahelp-quick-info"),
            FontColorOverride = Color.LightBlue,
            MouseFilter = Control.MouseFilterMode.Stop,
            DefaultCursorShape = Control.CursorShape.Hand,
        };
        link.OnKeyBindDown += args =>
        {
            if (args.Function != EngineKeyFunctions.UIClick || !CanRead)
                return;

            Open(targets);
            args.Handle();
        };
        control = link;
        return true;
    }

    private void Open(string targets)
    {
        var players = _entities.System<AdminSystem>().PlayerList;
        var entries = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical, SeparationOverride = 8 };
        var scroll = new ScrollContainer { MaxHeight = 380, HScrollEnabled = false, ReturnMeasure = true };
        scroll.AddChild(entries);
        var popup = new Popup();
        popup.AddChild(new PanelContainer { StyleClasses = { StyleClass.TooltipPanel }, Children = { scroll } });

        foreach (var pair in targets.Split(','))
        {
            var parts = pair.Split(':');
            if (parts.Length != 2 || !NetEntity.TryParse(parts[0], out var body) || !Guid.TryParse(parts[1], out var guid))
                continue;

            var user = new NetUserId(guid);
            var player = players.FirstOrDefault(info => info.SessionId == user);
            if (player == null)
                continue;

            var card = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Vertical };
            var roleName = _prototypes.TryIndex(player.RoleProto, out var role) ? role.Name : RoleTypePrototype.FallbackName;
            var roleText = _entities.System<SharedRoleSystem>().GetRoleSubtypeLabel(roleName, player.Subtype);
            card.AddChild(new Label { Text = $"{player.Username} · {player.CharacterName} · {player.PlaytimeString}" });
            if (player.IdentityName != player.CharacterName && !string.IsNullOrEmpty(player.IdentityName))
                card.AddChild(new Label { Text = player.IdentityName });
            card.AddChild(new Label { Text = $"{player.StartingJob} · {roleText}" });
            if (player.NetEntity != body)
                card.AddChild(new Label { Text = Loc.GetString("pirate-ahelp-previous-body", ("body", body.ToString())) });

            var buttons = new BoxContainer();
            void AddAction(string title, string command, string target)
            {
                if (command != "openahelp" && !_admins.CanCommand(command))
                    return;

                var button = new Button { Text = Loc.GetString(title) };
                button.OnPressed += _ =>
                {
                    popup.Close();
                    if (CanRead)
                        _console.ExecuteCommand($"{command} {target}");
                };
                buttons.AddChild(button);
            }

            AddAction("pirate-ahelp-panel", "playerpanel", user.ToString());
            AddAction("pirate-ahelp-message", "openahelp", user.ToString());
            AddAction("admin-player-actions-follow", "follow", body.ToString());
            AddAction("pirate-ahelp-logs", "adminlogs", user.ToString());
            card.AddChild(buttons);
            entries.AddChild(card);
        }

        if (entries.ChildCount == 0)
            entries.AddChild(new Label { Text = Loc.GetString("pirate-ahelp-missing") });
        popup.OpenAtMouse();
    }
}
