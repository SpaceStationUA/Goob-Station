// SPDX-License-Identifier: AGPL-3.0-only
// Pirate: ADT's participant and layer controls on the station's paint window.

using System.Linq;
using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.Paint;
using Robust.Client.UserInterface.Controls;
using static Content.Shared._Pirate.Paint.PaintSessionAction;

namespace Content.Goobstation.Client.Paint;

public sealed partial class PaintWindow
{
    private NetEntity _localArtist;
    private PaintSessionState? _session;
    private PaintParticipant? _participant;
    private PaintLayerInfo? _selected;
    private string _sessionTab = string.Empty;
    private Action<PaintSessionMessage>? _send;

    internal void InitializeSession(NetEntity user, PaintSessionState? state, Action<PaintSessionMessage> send)
    {
        _localArtist = user;
        _send = send;
        SessionToggle.OnToggled += _ => UpdateSessionControls();
        UpdateSession(state ?? new PaintSessionState());
    }

    internal void UpdateSession(PaintSessionState state)
    {
        _session = state;
        _participant = state.Members.FirstOrDefault(m => m.User == _localArtist);
        _selected = state.Layers.FirstOrDefault(l => l.Owner == _localArtist && l.Id == _participant?.Selected);
        _sessionTab = Loc.GetString("paint-session-open");
        SessionPanel.RemoveAllChildren();

        if (!state.Host.Valid)
        {
            SessionPanel.AddChild(new Label { Text = Loc.GetString("paint-session-start-hint") });
            SessionPanel.AddChild(Command("paint-session-start", new PaintSessionMessage(Start)));
        }
        else if (_participant != null)
        {
            var host = _localArtist == state.Host;
            if (_participant.Request == PaintRequest.Invited ||
                host && state.Members.Any(m => m.Request == PaintRequest.Requested))
                _sessionTab = Loc.GetString("paint-session-pending");
            else if (_selected != null)
                _sessionTab = Loc.GetString("paint-session-selected", ("layer", LayerName(_selected)));

            AddMembers(state, _participant, host);
            AddLayers(state, _participant, host);
        }

        UpdateSessionControls();
    }

    internal void UpdateSessionControls()
    {
        if (_send == null)
            return;

        var active = _session is { Host.Valid: true };
        var canDraw = !active || _participant is { Editor: true } && _selected is { Visible: true };
        SessionToggle.Visible = !_finished;
        SessionToggle.Text = SessionToggle.Pressed ? Loc.GetString("paint-session-tools") : _sessionTab;
        SessionToggle.ToolTip = SessionToggle.Text;
        SessionScroll.Visible = !_finished && SessionToggle.Pressed;
        ToolSpacer.Visible = _finished;
        EditPanel.Visible = !_finished && !SessionScroll.Visible;
        FinishPanel.Visible = !active || _session?.Host == _localArtist;
        Canvas.Interactive = HasTool && !_finished && canDraw;
        UndoButton.Disabled = !HasTool || active && _participant?.Editor != true;
        if (!Canvas.Interactive)
            Canvas.EndStroke();

        if (!_finished && HasTool)
            StatusLabel.Text = canDraw ? string.Empty : Loc.GetString("paint-session-read-only");
    }

    private void AddMembers(PaintSessionState state, PaintParticipant me, bool host)
    {
        var count = state.Members.Count(m => m.Editor);
        bool IsFull(NetEntity user) => count >= PaintSessionState.MaxEditors ||
            state.Layers.Length >= PaintSessionState.MaxLayers && state.Layers.All(l => l.Owner != user);
        Heading(Loc.GetString("paint-session-artists", ("count", count), ("max", PaintSessionState.MaxEditors)));
        foreach (var member in state.Members)
        {
            var name = member.Name;
            if (member.User == state.Host)
                name = Loc.GetString("paint-session-host", ("name", name));
            if (!member.Present)
                name = Loc.GetString("paint-session-away", ("name", name));

            SessionPanel.AddChild(new Label { Text = name, ToolTip = name, ClipText = true });
            if (!host || member.User == _localArtist)
                continue;

            var row = Row();
            if (member.Editor)
            {
                if (member.Present)
                    row.AddChild(Command("paint-session-transfer", new PaintSessionMessage(Transfer, member.User)));
                row.AddChild(Command("paint-session-remove", new PaintSessionMessage(Remove, member.User)));
            }
            else if (member.Request == PaintRequest.Requested)
            {
                row.AddChild(Command("paint-session-accept", new PaintSessionMessage(Accept, member.User), IsFull(member.User)));
                row.AddChild(Command("paint-session-decline", new PaintSessionMessage(Decline, member.User)));
            }
            else if (member.Request == PaintRequest.Invited)
                row.AddChild(new Label { Text = Loc.GetString("paint-session-wait") });
            else
                row.AddChild(Command("paint-session-invite", new PaintSessionMessage(Invite, member.User), IsFull(member.User)));
        }

        if (host)
            SessionPanel.AddChild(new Label { Text = Loc.GetString("paint-session-invite-hint") });
        else if (me.Editor)
            SessionPanel.AddChild(Command("paint-session-leave", new PaintSessionMessage(Leave)));
        else if (me.Request == PaintRequest.Invited)
        {
            Heading(Loc.GetString("paint-session-invited"));
            var row = Row();
            row.AddChild(Command("paint-session-accept", new PaintSessionMessage(Accept), IsFull(me.User)));
            row.AddChild(Command("paint-session-decline", new PaintSessionMessage(Decline)));
        }
        else if (me.Request == PaintRequest.Requested)
            SessionPanel.AddChild(Command("paint-session-cancel", new PaintSessionMessage(Cancel)));
        else
            SessionPanel.AddChild(Command("paint-session-request", new PaintSessionMessage(Request), IsFull(me.User) || !me.CanRequest));
    }

    private void AddLayers(PaintSessionState state, PaintParticipant me, bool host)
    {
        Heading(Loc.GetString("paint-session-layers", ("count", state.Layers.Length), ("max", PaintSessionState.MaxLayers)));
        if (me.Editor)
        {
            var full = state.Layers.Length >= PaintSessionState.MaxLayers ||
                       state.Layers.Count(l => l.Owner == _localArtist) >= PaintSessionState.MaxLayersPerMember;
            SessionPanel.AddChild(Command("paint-layer-create", new PaintSessionMessage(Create), full));
        }

        // List the topmost layer first, as in the composited painting.
        for (var i = state.Layers.Length - 1; i >= 0; i--)
        {
            var layer = state.Layers[i];
            var mine = layer.Owner == _localArtist && me.Editor;
            var title = Loc.GetString("paint-layer-title", ("name", LayerName(layer)), ("artist", layer.Artist),
                ("opacity", layer.Opacity));
            var select = new Button
            {
                Text = title,
                ToolTip = title,
                TextAlign = Label.AlignMode.Left,
                ClipText = true,
                Disabled = !mine,
                ToggleMode = true,
                Pressed = layer == _selected,
            };
            select.OnPressed += _ => SendAction(new PaintSessionMessage(Select, layer: layer.Id));
            SessionPanel.AddChild(select);
            if (mine || host)
            {
                var row = Row();
                row.AddChild(Command(layer.Visible ? "paint-layer-hide" : "paint-layer-show",
                    new PaintSessionMessage(Toggle, layer: layer.Id)));
                var delete = new ConfirmButton { Text = Loc.GetString("paint-layer-delete"), HorizontalExpand = true };
                delete.OnPressed += _ => SendAction(new PaintSessionMessage(Delete, layer: layer.Id));
                row.AddChild(delete);
            }

            if (_selected == layer && mine)
                AddLayerControls(layer, i, state.Layers.Length);
        }
    }

    private void AddLayerControls(PaintLayerInfo layer, int index, int total)
    {
        var row = Row();
        row.AddChild(Command("paint-layer-up", new PaintSessionMessage(Raise, layer: layer.Id), index == total - 1));
        row.AddChild(Command("paint-layer-down", new PaintSessionMessage(Lower, layer: layer.Id), index == 0));

        var opacity = Row();
        opacity.AddChild(Command("paint-layer-fainter", new PaintSessionMessage(Opacity, layer: layer.Id,
            opacity: (byte) Math.Max(0, layer.Opacity - 10)), layer.Opacity == 0));
        opacity.AddChild(Command("paint-layer-stronger", new PaintSessionMessage(Opacity, layer: layer.Id,
            opacity: (byte) Math.Min(100, layer.Opacity + 10)), layer.Opacity == 100));

        var rename = Row();
        var edit = new LineEdit
        {
            HorizontalExpand = true,
            Text = LayerName(layer),
            IsValid = text => text.Length <= PaintSessionState.MaxNameLength,
        };
        var save = new Button { Text = Loc.GetString("paint-layer-rename") };
        void RenameLayer() => SendAction(new PaintSessionMessage(Rename, layer: layer.Id, name: edit.Text));
        edit.OnTextEntered += _ => RenameLayer();
        save.OnPressed += _ => RenameLayer();
        rename.AddChild(edit);
        rename.AddChild(save);
    }

    private static string LayerName(PaintLayerInfo layer)
    {
        return layer.Name == "" ? Loc.GetString("paint-layer-default", ("number", layer.Id)) : layer.Name;
    }

    private void Heading(string text)
    {
        SessionPanel.AddChild(new Label { Text = text, StyleClasses = { "LabelHeading" } });
    }

    private BoxContainer Row()
    {
        var row = new BoxContainer { Orientation = BoxContainer.LayoutOrientation.Horizontal, SeparationOverride = 3 };
        SessionPanel.AddChild(row);
        return row;
    }

    private Button Command(string text, PaintSessionMessage action, bool disabled = false)
    {
        var button = new Button { Text = Loc.GetString(text), Disabled = disabled, HorizontalExpand = true };
        button.OnPressed += _ => SendAction(action);
        return button;
    }

    private void SendAction(PaintSessionMessage action)
    {
        Canvas.EndStroke();
        _send?.Invoke(action);
    }
}
