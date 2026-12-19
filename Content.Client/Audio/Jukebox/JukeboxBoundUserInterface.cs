// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Audio.Jukebox; // Pirate: jukebox records
using Content.Shared.Audio.Jukebox;
using Robust.Client.Audio;
using Robust.Client.UserInterface;
using Robust.Shared.Audio; // Pirate: jukebox records
using Robust.Shared.Audio.Components;
using Robust.Shared.Prototypes;

namespace Content.Client.Audio.Jukebox;

public sealed class JukeboxBoundUserInterface : BoundUserInterface
{
    [Dependency] private readonly IPrototypeManager _protoManager = default!;

    [ViewVariables]
    private JukeboxMenu? _menu;

    public JukeboxBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
        IoCManager.InjectDependencies(this);
    }

    protected override void Open()
    {
        base.Open();

        _menu = this.CreateWindow<JukeboxMenu>();

        _menu.OnPlayPressed += args =>
        {
            if (args)
            {
                SendMessage(new JukeboxPlayingMessage());
            }
            else
            {
                SendMessage(new JukeboxPauseMessage());
            }
        };

        _menu.OnStopPressed += () =>
        {
            SendMessage(new JukeboxStopMessage());
        };

        _menu.OnSongSelected += SelectSong;
        _menu.OnQueueMessage += SendMessage; // Pirate

        // Pirate: jukebox records
        _menu.OnRecordSelected += record =>
        {
            SendMessage(new JukeboxSelectRecordMessage(record));
        };

        _menu.OnEjectPressed += () =>
        {
            if (EntMan.TryGetComponent(Owner, out JukeboxComponent? jukebox) && jukebox.SelectedRecord is { } record)
                SendMessage(new JukeboxEjectRecordMessage(EntMan.GetNetEntity(record)));
        };
        // End Pirate: jukebox records

        // Pirate: Shuffle & Repeat
        _menu.OnModeChanged += playbackMode =>
        {
            SendMessage(new JukeboxSetPlaybackModeMessage(playbackMode));
        };
        // End Pirate: Shuffle & Repeat

        _menu.SetTime += SetTime;
        PopulateMusic();
        Reload();

        // Pirate: request after the open input, when this window can receive the reply.
        if (PlayerManager.LocalEntity is { } actor && UiSystem.IsUiOpen(Owner, UiKey, actor))
            SendPredictedMessage(new JukeboxQueueRequestMessage());
    }

    // Pirate: only open windows receive queue updates.
    protected override void ReceiveMessage(BoundUserInterfaceMessage message)
    {
        base.ReceiveMessage(message);
        if (message is JukeboxQueueMessage queue)
            _menu?.SetQueue(queue.Tracks);
    }

    /// <summary>
    /// Reloads the attached menu if it exists.
    /// </summary>
    public void Reload()
    {
        if (_menu == null || !EntMan.TryGetComponent(Owner, out JukeboxComponent? jukebox))
            return;

        _menu.SetAudioStream(jukebox.AudioStream);

        // Pirate: jukebox records - a selected record takes the place of the selected prototype,
        // and is what the eject button acts on.
        _menu.SetEjectEnabled(jukebox.SelectedRecord != null);

        if (jukebox.SelectedRecord != null &&
            EntMan.System<SharedJukeboxRecordSystem>().TryGetSelectedTrack((Owner, jukebox), out var recordPath, out var recordName))
        {
            _menu.SetSelectedSong(recordName, (float) GetTrackLength(recordPath).TotalSeconds);
            return;
        }
        // End Pirate: jukebox records

        if (_protoManager.Resolve(jukebox.SelectedSongId, out var songProto))
        {
            var length = EntMan.System<AudioSystem>().GetAudioLength(songProto.Path.Path.ToString());
            _menu.SetSelectedSong(songProto.Name, (float) length.TotalSeconds);
        }
        else
        {
            _menu.SetSelectedSong(string.Empty, 0f);
        }
    }

    public void PopulateMusic()
    {
        _menu?.Populate(_protoManager.EnumeratePrototypes<JukeboxPrototype>(), GetRecordTracks()); // Pirate: jukebox records
    }

    #region Pirate: jukebox records

    private List<(NetEntity Record, string Name)> GetRecordTracks()
    {
        var records = EntMan.System<SharedJukeboxRecordSystem>();
        var tracks = new List<(NetEntity, string)>();

        foreach (var record in records.GetRecords(Owner))
        {
            tracks.Add((EntMan.GetNetEntity(record.Owner), records.GetTrackName(record)));
        }

        return tracks;
    }

    // Uploaded tracks may not be available on this client yet.
    private TimeSpan GetTrackLength(string path)
    {
        try
        {
            return EntMan.System<AudioSystem>().GetAudioLength(new ResolvedPathSpecifier(path));
        }
        catch (Exception)
        {
            return TimeSpan.Zero;
        }
    }

    #endregion Pirate: jukebox records

    public void SelectSong(ProtoId<JukeboxPrototype> songid)
    {
        SendMessage(new JukeboxSelectedMessage(songid));
    }

    public void SetTime(float time)
    {
        var sentTime = time;

        // You may be wondering, what the fuck is this
        // Well we want to be able to predict the playback slider change, of which there are many ways to do it
        // We can't just use SendPredictedMessage because it will reset every tick and audio updates every frame
        // so it will go BRRRRT
        // Using ping gets us close enough that it SHOULD, MOST OF THE TIME, fall within the 0.1 second tolerance
        // that's still on engine so our playback position never gets corrected.
        if (EntMan.TryGetComponent(Owner, out JukeboxComponent? jukebox) &&
            EntMan.TryGetComponent(jukebox.AudioStream, out AudioComponent? audioComp))
        {
            audioComp.PlaybackPosition = time;
        }

        SendMessage(new JukeboxSetTimeMessage(sentTime));
    }

    // Pirate: Shuffle & Repeat
    protected override void UpdateState(BoundUserInterfaceState state)
    {
        base.UpdateState(state);
        _menu?.UpdateState(state);
    }
    // End Pirate
}
