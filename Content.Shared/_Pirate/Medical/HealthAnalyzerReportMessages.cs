// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Prototypes;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Medical;

public static class HealthAnalyzerReport
{
    private static readonly EntProtoId Handheld = "HandheldHealthAnalyzer";
    private static readonly EntProtoId Advanced = "AdvancedHealthAnalyzer";

    public static bool CanPrint(string? prototype) => prototype == Handheld.Id || prototype == Advanced.Id;

    public static string PrintLabel => Loc.TryGetString("analyzer-print-last-report", out var text)
        ? text
        : Loc.GetString("forensic-scanner-interface-print");
}

[Serializable, NetSerializable]
public sealed class HealthAnalyzerPrintReportMessage : BoundUserInterfaceMessage;
