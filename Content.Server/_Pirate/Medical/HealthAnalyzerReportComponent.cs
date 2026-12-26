// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Network;

namespace Content.Server._Pirate.Medical;

/// <summary>Transient, server-only copy of the handheld scanner's last completed examination.</summary>
[RegisterComponent]
public sealed partial class HealthAnalyzerReportComponent : Component
{
    public EntityUid Examiner;
    public NetUserId User;
    public string Text = string.Empty;
    public TimeSpan NextPrint;
}
