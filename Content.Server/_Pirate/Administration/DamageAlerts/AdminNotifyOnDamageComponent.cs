// SPDX-License-Identifier: AGPL-3.0-or-later

namespace Content.Server._Pirate.Administration.DamageAlerts;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class AdminNotifyOnDamageComponent : Component
{
    [AutoPausedField] public TimeSpan NextAlert;
    [DataField] public TimeSpan NotifyCooldown = TimeSpan.FromSeconds(15);
}
