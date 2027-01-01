// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.ArenaConsole;
using Content.Shared._Pirate.ArenaConsole.Components;

namespace Content.Server.Chat.Systems;

public sealed partial class ChatSystem
{
    private EntityUid ArenaSpeaker(EntityUid entity)
    {
        if (TryComp<ADTArenaAvatarComponent>(entity, out var avatar) &&
            avatar.Player is { } user &&
            TryComp<ADTArenaPlayerComponent>(user, out var player) &&
            player.Avatar == entity)
            return user;

        return entity;
    }
}
