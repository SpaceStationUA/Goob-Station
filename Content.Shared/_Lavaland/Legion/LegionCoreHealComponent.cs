// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Audio;
using Robust.Shared.Prototypes;

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent]
public sealed partial class LegionCoreHealComponent : Component
{
    [DataField]
    public float InstantHeal = 25f;

    [DataField]
    public float InstantBleedStop = 50f;

    [DataField]
    public float InstantBlood = 30f;

    [DataField]
    public List<string> TickDamageTypes = new()
    {
        "Blunt", "Slash", "Piercing",
        "Heat", "Shock", "Cold", "Caustic",
        "Asphyxiation", "Bloodloss",
        "Poison",
    };

    [DataField]
    public float TickHeal = 3f;

    [DataField]
    public float TickBleedStop = 10f;

    [DataField]
    public float TickBlood = 10f;

    [DataField]
    public float TickBoneHeal = 5f;

    [DataField]
    public float TickOrganHeal = 6f;

    [DataField]
    public TimeSpan Duration = TimeSpan.FromSeconds(23);

    [DataField]
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    [DataField]
    public TimeSpan RepeatWindow = TimeSpan.FromMinutes(5);

    [DataField]
    public float RepeatMultiplier = 0.75f;

    [DataField]
    public int CorruptionThreshold = 3;

    [DataField]
    public EntProtoId Effect = "EffectLegionCoreDestroyed";

    [DataField]
    public string StatusEffect = "LegionCoreAdrenaline";

    [DataField]
    public List<string> Whispers = new()
    {
        "legion-core-whisper-1",
        "legion-core-whisper-2",
        "legion-core-whisper-3",
    };

    [DataField]
    public List<string> CorruptionWhispers = new()
    {
        "legion-core-corrupt-1",
        "legion-core-corrupt-2",
        "legion-core-corrupt-3",
        "legion-core-corrupt-4",
    };

    [DataField]
    public Dictionary<int, string> Thoughts = new()
    {
        { 2, "legion-core-thought-2" },
        { 3, "legion-core-thought-3" },
    };

    [DataField]
    public LegionHallucinationMode CorruptionMode = LegionHallucinationMode.Both;

    [DataField]
    public float CorruptionRange = 24f;

    [DataField]
    public float ReplaceFraction = 0.4f;

    [DataField]
    public int ReplaceMin = 1;

    [DataField]
    public TimeSpan CorruptionDuration = TimeSpan.FromMinutes(10);

    [DataField]
    public TimeSpan SleepCureMin = TimeSpan.FromSeconds(60);

    [DataField]
    public TimeSpan SleepCureMax = TimeSpan.FromSeconds(120);

    [DataField]
    public SoundSpecifier? UseSound;

    [DataField]
    public SoundSpecifier CorruptionSound = new SoundPathSpecifier("/Audio/_Lavaland/Mobs/legion_spawn.ogg");
}
