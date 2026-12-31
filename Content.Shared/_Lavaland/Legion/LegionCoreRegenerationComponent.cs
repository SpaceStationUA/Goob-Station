// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Shared._Lavaland.Legion;

[RegisterComponent]
public sealed partial class LegionCoreRegenerationComponent : Component
{
    public TimeSpan EndTime;
    public TimeSpan NextTick;
    public TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    public List<string> TickDamageTypes = new();
    public float TickHeal;
    public float TickBleedStop;
    public float TickBlood;
    public float TickBoneHeal;
    public float TickOrganHeal;
}
