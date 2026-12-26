// SPDX-License-Identifier: AGPL-3.0-or-later

using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Medical;

[Serializable, NetSerializable]
public sealed class HealthAnalyzerReportReadyMessage : BoundUserInterfaceMessage;

[Serializable, NetSerializable]
public sealed class HealthAnalyzerPrintReportMessage : BoundUserInterfaceMessage;
