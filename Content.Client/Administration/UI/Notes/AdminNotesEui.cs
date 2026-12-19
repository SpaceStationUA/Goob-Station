// SPDX-License-Identifier: MIT

using Content.Client.Eui;
using Robust.Client.UserInterface.CustomControls; // Pirate
using Content.Shared.Administration.Notes;
using Content.Shared.Eui;
using JetBrains.Annotations;
using static Content.Shared.Administration.Notes.AdminNoteEuiMsg;

namespace Content.Client.Administration.UI.Notes;

[UsedImplicitly]
public sealed class AdminNotesEui : BaseEui
{
    public AdminNotesEui()
    {
        NoteWindow = new AdminNotesWindow();
        NoteControl = NoteWindow.Notes;

        NoteControl.NoteChanged += (id, type, text, severity, secret, expiryTime) => SendMessage(new EditNoteRequest(id, type, text, severity, secret, expiryTime));
        NoteControl.NewNoteEntered += (type, text, severity, secret, expiryTime) => SendMessage(new CreateNoteRequest(type, text, severity, secret, expiryTime));
        NoteControl.NoteDeleted += (id, type) => SendMessage(new DeleteNoteRequest(id, type));
        // Pirate: Starlight #7113. Keep this EUI until the last editor closes.
        NoteControl.EditorOpened += TrackWindow;
        TrackWindow(NoteWindow);
    }

    private readonly HashSet<BaseWindow> _windows = [];

    private void TrackWindow(BaseWindow window)
    {
        _windows.Add(window);
        window.OnClose += () =>
        {
            if (_windows.Remove(window) && _windows.Count == 0)
                SendMessage(new CloseEuiMessage());
        };
    }

    public override void Closed()
    {
        base.Closed();
        // Pirate: a server close (including lost permissions) also closes detached editors.
        NoteControl.EditorOpened -= TrackWindow;
        var open = new List<BaseWindow>(_windows);
        _windows.Clear();
        foreach (var window in open)
            window.Close();
    }

    private AdminNotesWindow NoteWindow { get; }

    private AdminNotesControl NoteControl { get; }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not AdminNotesEuiState s || !NoteWindow.IsOpen) // Pirate
        {
            return;
        }

        NoteWindow.SetTitlePlayer(s.NotedPlayerName);
        NoteControl.SetPlayerName(s.NotedPlayerName);
        NoteControl.SetNotes(s.Notes);
        NoteControl.SetPermissions(s.CanCreate, s.CanDelete, s.CanEdit);
    }

    public override void Opened()
    {
        NoteWindow.OpenCentered();
    }
}