// SPDX-License-Identifier: AGPL-3.0-or-later
// Starlight #6513, adapted to Pirate's evacuation vote.

using Content.Server.Administration;
using Content.Server.RoundEnd;
using Content.Shared.Administration;
using Robust.Shared.Toolshed;

namespace Content.Server._Pirate.Administration.Toolshed;

[ToolshedCommand, AdminCommand(AdminFlags.Round | AdminFlags.Fun)]
public sealed class TickerCommand : ToolshedCommand
{
    [CommandImplementation("changeshifttime")]
    public void ChangeShiftTime(IInvocationContext ctx, float seconds)
    {
        ctx.WriteLine(GetSys<RoundEndSystem>().AdjustAutoCall(ctx.Session, seconds));
    }
}
