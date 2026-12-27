// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Administration.Systems;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Pirate.Administration.Commands;

[AdminCommand(AdminFlags.Spawn)]
public sealed class ToggleSpawnEffectCommand : LocalizedEntityCommands
{
    [Dependency] private readonly SpawnEffectSystem _effects = default!;

    public override string Command => "togglespawneffect";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (shell.Player is not { } player)
        {
            shell.WriteError(Loc.GetString("shell-cannot-run-command-from-server"));
            return;
        }

        if (args.Length > 1 || !_effects.TrySetEffect(player.UserId, args.Length == 0 ? null : args[0]))
        {
            shell.WriteError(Help);
            return;
        }

        shell.WriteLine(args.Length == 0
            ? Loc.GetString("cmd-togglespawneffect-disabled")
            : Loc.GetString("cmd-togglespawneffect-enabled", ("effect", args[0])));
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length != 1)
            return CompletionResult.Empty;

        return CompletionResult.FromHintOptions(new[]
        {
            new CompletionOption(SpawnEffectSystem.Bluespace, Loc.GetString("cmd-togglespawneffect-blue")),
            new CompletionOption(SpawnEffectSystem.Redspace, Loc.GetString("cmd-togglespawneffect-red")),
        }, Loc.GetString("cmd-togglespawneffect-hint"));
    }
}
