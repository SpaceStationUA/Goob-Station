// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Shared._Pirate.Audio.Jukebox;
using Robust.Client.UserInterface.Controls;

namespace Content.Client.Audio.Jukebox;

public sealed partial class JukeboxMenu
{
    private readonly Dictionary<object, string> _tracks = new();
    private JukeboxTrack[] _queue = [];
    public event Action<BoundUserInterfaceMessage>? OnQueueMessage;

    private void FilterTracks()
    {
        var query = TrackSearch.Text.Trim();
        MusicList.Clear();
        MusicList.Add(_tracks.Where(t => t.Value.Contains(query, StringComparison.OrdinalIgnoreCase))
            .Select(t => new ItemList.Item(MusicList) { Text = t.Value, Metadata = t.Key }));
    }

    private void Enqueue(object key)
    {
        if (_queue.Length >= JukeboxQueue.Limit)
            return;

        var track = key is NetEntity record
            ? new JukeboxTrack(null, record)
            : new JukeboxTrack((string) key, null);
        OnQueueMessage?.Invoke(new JukeboxEnqueueMessage(track));
    }

    public void SetQueue(JukeboxTrack[] tracks)
    {
        _queue = tracks;
        RefreshQueue();
    }

    private void RefreshQueue()
    {
        QueueTitle.Text = Loc.GetString("pirate-jukebox-count", ("count", _queue.Length), ("limit", JukeboxQueue.Limit));
        QueueScroll.Visible = _queue.Length != 0;
        QueueRows.DisposeAllChildren();
        for (var i = 0; i < _queue.Length; i++)
        {
            var index = i;
            var track = _queue[i];
            object key = track.Record is { } record ? record : track.SongId!;
            var name = _tracks.GetValueOrDefault(key, Loc.GetString("jukebox-record-unknown-track"));
            var row = new BoxContainer();
            row.AddChild(new Label { Text = name, ToolTip = name, ClipText = true, HorizontalExpand = true });
            row.AddChild(EditButton("↑", -1, index == 0));
            row.AddChild(EditButton("↓", 1, index == _queue.Length - 1));
            row.AddChild(EditButton("×", 0, false));
            QueueRows.AddChild(row);

            Button EditButton(string text, int offset, bool disabled)
            {
                var button = new Button { Text = text, Disabled = disabled };
                button.OnPressed += _ => OnQueueMessage?.Invoke(new JukeboxEditQueueMessage(index, track, offset));
                return button;
            }
        }
    }
}
