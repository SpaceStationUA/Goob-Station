// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared.Xenoarchaeology.Artifact.Components;
using Robust.Shared.GameStates;
using Robust.Shared.Serialization;

namespace Content.Shared._Pirate.Xenoarchaeology;

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AdvancedNodeScannerComponent : Component
{
    public const string SourcePort = "AdvancedNodeScannerSender";
    public const string SinkPort = "AdvancedNodeScannerReceiver";
    public const int HistoryLimit = 32;

    [AutoNetworkedField]
    public EntityUid? AnalyzerEntity;

    [DataField, AutoNetworkedField]
    public float PointMultiplier = 1.05f;

    [AutoNetworkedField]
    public List<ArtifactScanAttempt> History = new();

    public void Record(ArtifactScanAttempt attempt)
    {
        if (History.Count >= HistoryLimit)
            History.RemoveAt(0);

        History.Add(attempt);
    }
}

[RegisterComponent, NetworkedComponent, AutoGenerateComponentState]
public sealed partial class AdvancedNodeScannerReceiverComponent : Component
{
    [AutoNetworkedField]
    public EntityUid? Scanner;
}

[Serializable, NetSerializable]
public sealed record ArtifactScanAttempt(
    NetEntity Artifact,
    TimeSpan FinishedAt,
    int[] TriggeredNodes,
    bool ArtifexiumApplied,
    string? UnlockedNode);

[ByRefEvent]
public readonly record struct ArtifactScanFinishedEvent(XenoArtifactUnlockingComponent Attempt, EntityUid? UnlockedNode);

[Serializable, NetSerializable]
public enum AdvancedNodeScannerVisuals : byte
{
    Linked,
}

[Serializable, NetSerializable]
public enum AdvancedNodeScannerVisualLayers : byte
{
    Base,
}
