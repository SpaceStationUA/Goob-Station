// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Shared.Chat;
using Content.Shared.Ghost;
using Robust.Client.UserInterface;
using Robust.Shared.Input;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Client.UserInterface.Systems.Chat.Widgets;

public partial class ChatBox
{
    [Dependency] private readonly ISharedPlayerManager _players = default!;
    [Dependency] private readonly IEntityNetworkManager _network = default!;

    private readonly record struct Speaker(NetEntity Entity, GameTick AttachedAt);
    private readonly Dictionary<int, Speaker> _lineSenders = new();
    private (int Line, Speaker Sender, Vector2 Position)? _followPress;

    private void InitializeGhostFollow()
    {
        // SearchResults owns its own click and only jumps to the matching line.
        Contents.OnKeyBindDown += OnFollowPress;
        Contents.OnKeyBindUp += OnFollowRelease;
        Contents.OnMouseExited += _ => _followPress = null;
    }

    private void TrackSender(ChatMessage msg, int line)
    {
        // Equal text can be coalesced even when two players share a display name.
        if (msg.SenderAttachedAt is not { } attachedAt || msg.IsAnnouncement || !msg.SenderEntity.IsValid())
        {
            _lineSenders.Remove(line);
            return;
        }

        var sender = new Speaker(msg.SenderEntity, attachedAt);
        if (_lastLineRepeatCount > 0 && (!_lineSenders.TryGetValue(line, out var previous) || previous != sender))
            _lineSenders.Remove(line);
        else
            _lineSenders[line] = sender;
    }

    private bool CanFollowAt(GUIBoundKeyEventArgs args)
    {
        if (SearchRow.Visible || !Contents.Visible || !_entManager.HasComponent<GhostComponent>(_players.LocalEntity))
            return false;

        // A link or a scrollbar may have received the original click.
        return UserInterfaceManager.MouseGetControl(args.PointerLocation) is not { } hit || hit == Contents;
    }

    private void OnFollowPress(GUIBoundKeyEventArgs args)
    {
        if (args.Function != EngineKeyFunctions.UIClick)
            return;

        _followPress = null;
        if (CanFollowAt(args) && Contents.EntryAtPixel(args.RelativePixelPosition, textOnly: true) is { } line &&
            _lineSenders.TryGetValue(line, out var sender) && sender.Entity != _entManager.GetNetEntity(_players.LocalEntity))
            _followPress = (line, sender, args.RelativePosition);
    }

    private void OnFollowRelease(GUIBoundKeyEventArgs args)
    {
        if (args.Function != EngineKeyFunctions.UIClick || _followPress is not { } press)
            return;

        _followPress = null;
        if (!CanFollowAt(args) || Vector2.DistanceSquared(press.Position, args.RelativePosition) > 16 ||
            Contents.EntryAtPixel(args.RelativePixelPosition, textOnly: true) != press.Line ||
            !_lineSenders.TryGetValue(press.Line, out var sender) || sender != press.Sender)
            return;

        // Radio and deadchat senders can be outside the client's view.
        _network.SendSystemNetworkMessage(new GhostWarpToTargetRequestEvent(sender.Entity, sender.AttachedAt));
        args.Handle();
    }
}
