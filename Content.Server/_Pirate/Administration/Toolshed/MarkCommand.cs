// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Starlight #6688, #6726. Keep the existing "marked" reader and per-session variable.

using System.Linq;
using Content.Server.Administration;
using Content.Shared.Administration;
using Robust.Shared.Toolshed;

namespace Content.Server._Pirate.Administration.Toolshed;

[ToolshedCommand, AdminCommand(AdminFlags.Admin)]
public sealed class MarkCommand : ToolshedCommand
{
    private static IEnumerable<EntityUid> Current(IInvocationContext ctx)
        => ctx.ReadVar("marked") as IEnumerable<EntityUid> ?? [];

    // A selection may outlive an entity or even the round in which it was marked.
    internal static IEnumerable<EntityUid> LiveEntities(IEntityManager manager, IEnumerable<EntityUid> entities)
    {
        foreach (var uid in entities)
        {
            if (manager.TryGetComponent<MetaDataComponent>(uid, out var meta) &&
                meta.EntityLifeStage < EntityLifeStage.Terminating && !manager.IsQueuedForDeletion(uid))
                yield return uid;
        }
    }

    // Snapshot once, even if the input is a lazy pipeline over the current selection.
    private List<EntityUid> Store(IInvocationContext ctx, IEnumerable<EntityUid> entities)
    {
        var selection = LiveEntities(EntityManager, entities).ToList();
        ctx.WriteVar("marked", selection);
        return selection;
    }

    [CommandImplementation("set")]
    public EntityUid Set(IInvocationContext ctx, [PipedArgument] EntityUid entity)
    {
        Store(ctx, [entity]);
        return entity;
    }

    [CommandImplementation("set")]
    public List<EntityUid> Set(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities)
        => Store(ctx, entities.Distinct());

    [CommandImplementation("append")]
    public EntityUid Append(IInvocationContext ctx, [PipedArgument] EntityUid entity)
    {
        AppendGet(ctx, entity);
        return entity;
    }

    [CommandImplementation("append")]
    public List<EntityUid> Append(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities)
    {
        var input = entities.ToList();
        AppendGet(ctx, input);
        return input;
    }

    [CommandImplementation("appendget")]
    public List<EntityUid> AppendGet(IInvocationContext ctx, [PipedArgument] EntityUid entity)
        => AppendGet(ctx, [entity]);

    [CommandImplementation("appendget")]
    public List<EntityUid> AppendGet(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities)
        => Store(ctx, Current(ctx).Union(entities));

    [CommandImplementation("rm")]
    public EntityUid Remove(IInvocationContext ctx, [PipedArgument] EntityUid entity)
    {
        RemoveGet(ctx, entity);
        return entity;
    }

    [CommandImplementation("rm")]
    public List<EntityUid> Remove(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities)
    {
        var input = entities.ToList();
        RemoveGet(ctx, input);
        return input;
    }

    [CommandImplementation("rmget")]
    public List<EntityUid> RemoveGet(IInvocationContext ctx, [PipedArgument] EntityUid entity)
        => RemoveGet(ctx, [entity]);

    [CommandImplementation("rmget")]
    public List<EntityUid> RemoveGet(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities)
        => Store(ctx, Current(ctx).Except(entities));

    [CommandImplementation("clear")]
    public List<EntityUid> Clear(IInvocationContext ctx)
    {
        ctx.WriteVar("marked", null);
        return [];
    }

    [CommandImplementation("clear")]
    public List<EntityUid> Clear(IInvocationContext ctx, [PipedArgument] EntityUid entity) => Clear(ctx);

    [CommandImplementation("clear")]
    public List<EntityUid> Clear(IInvocationContext ctx, [PipedArgument] IEnumerable<EntityUid> entities) => Clear(ctx);
}
