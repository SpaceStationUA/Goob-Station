// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Speech; // Pirate: emote cooldown
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes; // Pirate: targeted gestures
using Content.Server.Chat.Systems;
using Robust.Shared.Prototypes;

namespace Content.Server.Speech;

public sealed partial class EmotesMenuSystem : EntitySystem
{
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly PirateEmoteCooldownSystem _pirateEmoteCooldown = default!; // Pirate: emote cooldown

    public override void Initialize()
    {
        base.Initialize();

        SubscribeAllEvent<PlayEmoteMessage>(OnPlayEmote);
    }

    private void OnPlayEmote(PlayEmoteMessage msg, EntitySessionEventArgs args)
    {
        var player = args.SenderSession.AttachedEntity;
        if (!player.HasValue)
            return;

        if (!_prototypeManager.Resolve(msg.ProtoId, out var proto) ||
            (proto.Category != EmoteCategory.Targeted && proto.ChatTriggers.Count == 0)) // Pirate: radial-only gestures
            return;

        if (!_pirateEmoteCooldown.CanEmote(player.Value)) // Pirate: emote cooldown
            return; // Pirate: emote cooldown

        // Pirate: resolve and validate the target at the moment the gesture is selected.
        string? target = null;
        if (proto.Category == EmoteCategory.Targeted && !TryGetTarget(player.Value, msg.Target, out target))
            return;

        if (_chat.TryEmoteWithChat(player.Value, proto, targetName: target)) // Pirate: emote cooldown
            _pirateEmoteCooldown.CommitEmote(player.Value); // Pirate: emote cooldown
    }
}
