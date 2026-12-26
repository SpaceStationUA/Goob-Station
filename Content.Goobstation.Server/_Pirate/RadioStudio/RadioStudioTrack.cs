// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace Content.Goobstation.Server.VoiceChat;

// Shared with Content.Packaging so the server always ships exactly the studio's allowlist.
public sealed record RadioStudioTrack(
    [property: JsonIgnore] string File,
    string Name,
    string Artist,
    string License,
    string Source)
{
    public string Url => $"library/{File}.ogg";

    [JsonIgnore]
    public string ResourcePath => $"/Audio/_Goobstation/RadioStation/music/{File}.ogg";

    // Credits from RadioStation/music/attributions.yml and PMMUSIC/attributions.yml.
    public static readonly IReadOnlyDictionary<string, RadioStudioTrack> Library = new[]
    {
        MacLeod("LateNightRadio", "Late Night Radio"),
        MacLeod("BoogieParty", "Boogie Party"),
        MacLeod("Corncob", "Corncob"),
        MacLeod("DeadlyRoulette", "Deadly Roulette"),
        MacLeod("JingleBells", "Jingle Bells"),
        MacLeod("MesmerizingGalaxyLoop", "Mesmerizing Galaxy Loop"),
        Station("GetThatAntag!", "Get That Antag!"),
        Station("EphedrineOverdose", "Ephedrine Overdose"),
        Station("TraitorousIntent", "Traitorous Intent"),
        Classical("Ride-of-the-Valkyries", "Ride of the Valkyries"),
        Classical("Romeo-and-Juliet", "Romeo and Juliet"),
        Classical("The-Flower-Duet", "The Flower Duet"),
    }.ToDictionary(track => track.Url);

    private static RadioStudioTrack MacLeod(string file, string name) =>
        new(file, name, "Kevin MacLeod", "CC-BY-4.0", "https://incompetech.com/music/royalty-free/music.html");

    private static RadioStudioTrack Station(string file, string name) =>
        new(file, name, "mrjajkes", "CC-BY-3.0", "https://www.youtube.com/@mrjajkes");

    private static RadioStudioTrack Classical(string file, string name) =>
        new($"PMMUSIC/{file}-PM-Music", name, "PM Music", "CC-BY-3.0", "https://pmmusic.pro/downloads/");
}
