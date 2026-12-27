// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Robust.Shared.Audio;
using Robust.Shared.GameStates;
using Robust.Shared.Prototypes;

namespace Content.Shared._Pirate.ArenaConsole.Components;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState(raiseAfterAutoHandleState: true)]
public sealed partial class ADTArenaConsoleComponent : Component
{
    [AutoNetworkedField]
    public bool PoweredOn;

    [AutoNetworkedField]
    public TimeSpan BootedAt;

    [DataField]
    public string DiscSlot = "arena_disc";

    [DataField, AutoNetworkedField]
    public List<ProtoId<ADTArenaGamePrototype>> Installed = new();

    [DataField]
    public float PadRange = 6f;

    [DataField]
    public TimeSpan Countdown = TimeSpan.FromSeconds(3);

    [DataField]
    public TimeSpan PowerDelay = TimeSpan.FromSeconds(4);

    [DataField]
    public SoundSpecifier PairSound = new SoundPathSpecifier("/Audio/_Pirate/Arena/pair.ogg");

    [DataField]
    public SoundSpecifier PlugSound = new SoundPathSpecifier("/Audio/Machines/id_insert.ogg");

    [DataField]
    public SoundSpecifier PowerSound = new SoundPathSpecifier("/Audio/Machines/button.ogg");

    [DataField]
    public SoundSpecifier InstalledSound = new SoundPathSpecifier("/Audio/_Pirate/Arena/menu_select.ogg");

    [ViewVariables, AutoNetworkedField]
    public Dictionary<ADTArenaTeam, EntityUid> Pads = new();

    [ViewVariables, AutoNetworkedField]
    public EntityUid? Tv;

    [ViewVariables, AutoNetworkedField]
    public bool HasPicture;

    [ViewVariables, AutoNetworkedField]
    public ProtoId<ADTArenaGamePrototype>? Disc;

    [ViewVariables, AutoNetworkedField]
    public ProtoId<ADTArenaGamePrototype>? Installing;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan InstallStart;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan InstallEnd;

    [ViewVariables, AutoNetworkedField]
    public ProtoId<ADTArenaGamePrototype>? RunningGame;

    [ViewVariables, AutoNetworkedField]
    public int RunningMode;

    [ViewVariables, AutoNetworkedField]
    public TimeSpan? StartAt;

    [ViewVariables, AutoNetworkedField]
    public List<ADTArenaTeam> Playing = new();

    [ViewVariables, AutoNetworkedField]
    public Dictionary<ADTArenaTeam, int> Scores = new();

    [ViewVariables]
    public TimeSpan NextPower;

    public float InstallProgress(TimeSpan now)
    {
        var total = (InstallEnd - InstallStart).TotalSeconds;

        if (total <= 0)
            return 1f;

        return Math.Clamp((float) ((now - InstallStart).TotalSeconds / total), 0f, 1f);
    }
}
