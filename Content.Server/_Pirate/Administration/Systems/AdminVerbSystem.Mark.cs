// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Starlight #6726.

using Content.Shared.Database;
using Content.Shared.Verbs;
using Robust.Shared.Player;
using Robust.Shared.Utility;

namespace Content.Server.Administration.Systems;

public sealed partial class AdminVerbSystem
{
    private void AddMarkVerbs(GetVerbsEvent<Verb> args, ICommonSession player)
    {
        // No Toolshed evaluation on menu open. Removing a missing entity is a no-op.
        Add("toolshed-verb-mark", "mark:set", 4,
            new SpriteSpecifier.Rsi(new("/Textures/_Pirate/Interface/VerbIcons/admin_mark.rsi"), "cross_dot"));
        Add("toolshed-verb-append-marked", "mark:append", 3,
            new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/insert.svg.192dpi.png")));
        Add("toolshed-verb-rm-marked", "mark:rm", 2,
            new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/eject.svg.192dpi.png")));
        Add("toolshed-verb-clear-marked", "mark:clear", 1,
            new SpriteSpecifier.Texture(new("/Textures/Interface/VerbIcons/delete_transparent.svg.192dpi.png")));

        void Add(string key, string command, int priority, SpriteSpecifier icon)
        {
            args.Verbs.Add(new Verb
            {
                Text = Loc.GetString(key),
                Message = Loc.GetString(key + "-description"),
                Category = VerbCategory.Mark,
                Icon = icon,
                Priority = priority,
                Impact = LogImpact.Low,
                Act = () => _toolshed.InvokeCommand(player, command, args.Target, out _),
            });
        }
    }
}
