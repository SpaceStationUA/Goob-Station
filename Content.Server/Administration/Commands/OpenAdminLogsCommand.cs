// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Administration.Managers; // Pirate
using Content.Server.EUI;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server.Administration.Commands;

[AdminCommand(AdminFlags.Logs)]
public sealed class OpenAdminLogsCommand : LocalizedEntityCommands
{
    [Dependency] private readonly EuiManager _euiManager = default!;

    // Pirate: also accept a participant's UUID or username.
    [Dependency] private readonly IPlayerLocator _locator = default!;
    [Dependency] private readonly IAdminManager _admins = default!;

    public override string Command => Cmd;
    public const string Cmd = "adminlogs";

    public override async void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        Guid? target = null;
        if (args.Length > 1)
        {
            shell.WriteError(Help);
            return;
        }

        if (args.Length == 1)
        {
            if (Guid.TryParse(args[0], out var user))
                target = user;
            else
            {
                var found = await _locator.LookupIdByNameAsync(args[0]);
                if (found == null)
                {
                    shell.WriteError(Loc.GetString("cmd-playerpanel-invalid-player"));
                    return;
                }

                target = found.UserId.UserId;
            }
        }

        if (_admins.HasAdminFlag(player, AdminFlags.Logs))
            _euiManager.OpenEui(new AdminLogsEui { InitialPlayer = target }, player);
    }
}