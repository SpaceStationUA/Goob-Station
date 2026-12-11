// SPDX-License-Identifier: MIT
// Ported from ss14Starlight/space-station-14#7400.

using System.Linq;
using Content.Server.Administration;
using Content.Shared._Pirate.StationGoals;
using Content.Shared.Administration;
using Robust.Shared.Console;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.StationGoals;

[AdminCommand(AdminFlags.Admin)]
public sealed partial class StationGoalCommand : LocalizedEntityCommands
{
    [Dependency] private StationGoalSystem _goals = default!;
    [Dependency] private IPrototypeManager _proto = default!;

    public override string Command => "stationgoal";

    private static readonly string[] _subCommands = ["list", "refresh", "propose", "activate", "progress", "complete", "cancel", "vote"];

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        if (args.Length == 0)
        {
            shell.WriteError(Help);
            return;
        }

        var query = EntityManager.EntityQueryEnumerator<StationGoalsComponent>();
        if (!query.MoveNext(out var uid, out var comp))
        {
            shell.WriteError("Станцій із цілями немає.");
            return;
        }

        var station = new Entity<StationGoalsComponent>(uid, comp);
        switch (args[0])
        {
            case "list":
                shell.WriteLine($"Пропозиції — {string.Join(", ", comp.Offers)}");
                foreach (var active in comp.Active)
                    shell.WriteLine($"Активна ціль — {active.Goal} [{string.Join(", ", active.Progress.Select(p => p.Value))}]");
                shell.WriteLine($"Завершені цілі — {string.Join(", ", comp.Finished)}");
                break;
            case "refresh":
                _goals.RefreshOffers((station, station.Comp));
                shell.WriteLine($"Пропозиції — {string.Join(", ", comp.Offers)}");
                break;
            case "propose" when args.Length >= 2:
                shell.WriteLine(_goals.TryPropose(station, string.Join(" ", args.Skip(1)))
                    ? "Завдання ПЦК додано до голосування."
                    : "Завдання недоступне. Перевірте активні цілі, голосування та довжину тексту (до 400 символів).");
                break;
            case "vote":
                shell.WriteLine(_goals.TryStartVote(station) ? "Голосування розпочато." : "Не вдалося розпочати голосування.");
                break;
            case "activate" when args.Length >= 2:
                shell.WriteLine(_goals.TryActivate(station, args[1], force: true) ? "Ціль активовано." : "Не вдалося активувати ціль.");
                break;
            case "progress" when args.Length >= 2:
                var value = 1f;
                if (args.Length >= 3 && (!float.TryParse(args[2], out value) || !float.IsFinite(value)))
                {
                    shell.WriteError("Вкажіть скінченне число.");
                    return;
                }

                _goals.ReportProgress(uid, args[1], value);
                shell.WriteLine($"Встановлено {args[1]} = {value}.");
                break;
            case "complete" when args.Length >= 2:
            case "cancel" when args.Length >= 2:
                if (comp.Active.FirstOrDefault(a => a.Goal == args[1]) is not { } goal)
                {
                    shell.WriteError("Ця ціль неактивна.");
                    return;
                }

                if (args[0] == "complete")
                    _goals.CompleteGoal(station, goal);
                else
                    _goals.FailGoal(station, goal, announce: false);
                shell.WriteLine("Готово.");
                break;
            default:
                shell.WriteError(Help);
                break;
        }
    }

    public override CompletionResult GetCompletion(IConsoleShell shell, string[] args)
    {
        if (args.Length == 1)
            return CompletionResult.FromOptions(_subCommands);

        if (args.Length == 2 && args[0] is "activate" or "complete" or "cancel")
            return CompletionResult.FromHintOptions(CompletionHelper.PrototypeIDs<StationGoalPrototype>(proto: _proto), "<goal>");

        if (args.Length == 2 && args[0] == "progress")
            return CompletionResult.FromHint("<key>");

        if (args.Length == 3 && args[0] == "progress")
            return CompletionResult.FromHint("<value>");

        return CompletionResult.Empty;
    }
}
