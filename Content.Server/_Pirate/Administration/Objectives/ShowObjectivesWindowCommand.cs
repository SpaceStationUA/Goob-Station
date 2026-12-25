// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: OmuStation #1916.

using System.Linq;
using Content.Server.Administration;
using Content.Server.Administration.Managers;
using Content.Shared.Administration;
using Robust.Server.Player;
using Robust.Shared.Console;

namespace Content.Server._Pirate.Administration.Objectives;

[AdminCommand(AdminFlags.Debug)]
public sealed class ShowObjectivesWindowCommand : LocalizedEntityCommands
{
    [Dependency] private readonly IPlayerManager _players = default!;
    [Dependency] private readonly IAdminManager _admins = default!;
    [Dependency] private readonly ShowObjectivesWindowSystem _objectives = default!;

    public override string Command => "showobjectives";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } admin)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length > 1)
        {
            shell.WriteError(Help);
            return;
        }

        var target = admin;
        if (args.Length == 1 && !_players.TryGetSessionByUsername(args[0], out target))
        {
            shell.WriteError(Loc.GetString("shell-target-player-does-not-exist"));
            return;
        }

        if (!_objectives.Show(admin, target))
            shell.WriteError(Loc.GetString("command-view-objectives-window-no-objectives", ("player", target.Name)));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1 || shell.Player is not { } admin || !_admins.HasAdminFlag(admin, AdminFlags.Debug))
            return CompletionResult.Empty;

        var names = _players.Sessions.Where(_objectives.HasObjectives).Select(session => session.Name).OrderBy(name => name);
        return CompletionResult.FromHintOptions(names.ToArray(), Loc.GetString("shell-argument-username-hint"));
    }
}
