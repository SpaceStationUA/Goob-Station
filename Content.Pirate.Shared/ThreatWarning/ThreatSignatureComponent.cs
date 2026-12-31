// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Pirate.Shared.ThreatWarning;

[RegisterComponent]
public sealed partial class ThreatSignatureComponent : Component
{
    [DataField]
    public bool Mega;

    [DataField]
    public float WarnRange = 25f;

    [DataField]
    public float DangerRange = 10f;

    [DataField]
    public float Margin = 6f;

    [DataField]
    public float Cooldown = 60f;
}
