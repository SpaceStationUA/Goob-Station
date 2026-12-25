// SPDX-License-Identifier: AGPL-3.0-or-later
// Adapted from Trauma Station's EntityReportCommand.

using System.Linq;
using System.Text;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Console;

namespace Content.Server._Pirate.Administration.Commands;

[AdminCommand(AdminFlags.Debug)]
public sealed class EntityReportCommand : LocalizedCommands
{
    [Dependency] private readonly IEntityManager _entities = default!;

    public override string Command => "entityreport";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var limit = 10;
        if (args.Length > 1 || args.Length == 1 && (!int.TryParse(args[0], out limit) || limit is < 1 or > 100))
        {
            shell.WriteError(Help);
            return;
        }

        var counts = new Dictionary<string, int>();
        var total = 0;
        var query = _entities.AllEntityQueryEnumerator<MetaDataComponent>();
        while (query.MoveNext(out _, out var meta))
        {
            var id = meta.EntityPrototype?.ID ?? string.Empty;
            counts[id] = counts.GetValueOrDefault(id) + 1;
            total++;
        }

        var result = new StringBuilder(Loc.GetString("pirate-admin-entity-count", ("total", total)));
        foreach (var (id, count) in counts.OrderByDescending(pair => pair.Value)
                     .ThenBy(pair => pair.Key, StringComparer.Ordinal).Take(limit))
        {
            var name = id.Length == 0 ? Loc.GetString("pirate-admin-no-prototype") : id;
            result.AppendLine().Append($"{name}  {count}  ({100d * count / total:0.0}%)");
        }

        shell.WriteLine(result.ToString());
    }
}
