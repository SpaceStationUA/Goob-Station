// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Emotes;
using Robust.Shared.Input.Binding;

namespace Content.Client.UserInterface.Systems.Emotes;

// Based on Impstation #4460. Client-only placeholders (e.g. hidden pockets) have no valid target.
public sealed partial class EmotesUIController
{
    private bool HandleEmoteKey(in PointerInputCmdHandler.PointerInputCmdArgs args)
    {
        ToggleEmotesMenu(false, args.EntityUid);
        return true;
    }

    private NetEntity? GetEmoteTarget(EntityUid? target)
    {
        if (target is not { Valid: true } uid || !EntityManager.TryGetNetEntity(uid, out var net) ||
            net.Value.IsClientSide() || _playerManager.LocalEntity is not { } player ||
            !EntityManager.System<EmoteTargetSystem>().CanTarget(player, uid))
            return null;

        return net;
    }
}
