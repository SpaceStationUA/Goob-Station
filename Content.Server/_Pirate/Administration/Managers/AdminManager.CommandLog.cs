// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station #2591 and #2958, using Pirate's command permissions and existing audit logs.

using Content.Server.Administration.Logs;
using Content.Shared.Database;
using Robust.Shared.Console;

namespace Content.Server.Administration.Managers;

public sealed partial class AdminManager
{
    [Dependency] private readonly IAdminLogManager _commandLog = default!;

    private void OnCommandExecuted(IConsoleShell shell, string command, string raw, string[] args)
    {
        // The engine fires this before execution. Never record free-form arguments, messages or secrets.
        if (!_commandPermissions.AdminCommands.ContainsKey(command) ||
            _commandPermissions.AnyCommands.Contains(command) ||
            command is "adminlogs" or "changecvar" or "playglobalsound" or "temprankadd" or "temprankremove"
                or "rankwhitelistadd" or "rankwhitelistremove" or "spy")
            return;

        var impact = command switch
        {
            "cvar" or "endround" or "golobby" or "restartround" or "restartroundnow" or "wipecurrency" => LogImpact.Extreme,
            "ban" or "roleban" or "pardon" or "unban" => LogImpact.High,
            "aghost" or "delaystart" or "startround" or "readyall" => LogImpact.Medium,
            _ => LogImpact.Low,
        };

        if (shell.Player is { } player)
            _commandLog.Add(LogType.AdminCommands, impact, $"{player:actor} invoked admin command '{command}'.");
        else
            _commandLog.Add(LogType.AdminCommands, impact, $"Server console invoked admin command '{command}'.");
    }
}
