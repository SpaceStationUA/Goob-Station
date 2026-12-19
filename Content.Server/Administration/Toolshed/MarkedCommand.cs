// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Administration.Toolshed; // Pirate
using Content.Shared.Administration;
using Robust.Shared.Toolshed;

namespace Content.Server.Administration.Toolshed;

[ToolshedCommand, AnyCommand]
public sealed class MarkedCommand : ToolshedCommand
{
    [CommandImplementation]
    public IEnumerable<EntityUid> Marked(IInvocationContext ctx)
    {
        var marked = ctx.ReadVar("marked") as IEnumerable<EntityUid>;
        // Pirate: skip deleted entities even before the next change to $marked.
        return marked == null ? Array.Empty<EntityUid>() : MarkCommand.LiveEntities(EntityManager, marked);
    }
}