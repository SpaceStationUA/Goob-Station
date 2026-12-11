// SPDX-License-Identifier: AGPL-3.0-only

using Content.Shared._Pirate.Xenoarchaeology;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Utility;

namespace Content.Client.Xenoarchaeology.Ui;

public sealed partial class AnalysisConsoleMenu
{
    private TimeSpan _nextRefresh;
    private ArtifactScanAttempt? _lastAttempt;
    private EntityUid? _lastArtifact;

    private void ApplyScannerBonus(FormattedMessage message)
    {
        var sum = _ent.System<AdvancedNodeScannerSystem>().ApplyBonus(_owner.Comp, _extractionSum);
        if (sum == _extractionSum)
            return;

        message.AddText(Loc.GetString("advanced-node-bonus", ("points", sum - _extractionSum)));
        message.PushNewline();
        _extractionSum = sum;
    }

    private void UpdateScanner()
    {
        if (_timing.CurTime < _nextRefresh)
            return;
        _nextRefresh = _timing.CurTime + TimeSpan.FromMilliseconds(100);

        GraphControl.TriggeredNodes.Clear();
        if (!_artifactAnalyzer.TryGetArtifactFromConsole(_owner, out var current) ||
            _ent.System<AdvancedNodeScannerSystem>().GetScanner(_owner.Comp) is not { } scanner)
        {
            ScannerPanel.Visible = false;
            _lastArtifact = null;
            return;
        }

        var artifact = current.Value;
        var id = _ent.GetNetEntity(artifact.Owner);
        var latest = scanner.History.FindLast(entry => entry.Artifact == id);

        ScannerPanel.Visible = true;
        ScannerHistory.Visible = HistoryButton.Pressed;

        if (_lastArtifact != artifact.Owner || !ReferenceEquals(latest, _lastAttempt))
        {
            _lastArtifact = artifact.Owner;
            _lastAttempt = latest;
            AttemptList.RemoveAllChildren();
            HistoryButton.Disabled = latest == null;

            for (var i = scanner.History.Count - 1; i >= 0; i--)
            {
                var entry = scanner.History[i];
                if (entry.Artifact != id)
                    continue;

                var nodes = new List<string>();
                foreach (var index in entry.TriggeredNodes)
                {
                    if (_xenoArtifact.TryGetNode((artifact.Owner, artifact.Comp), index, out var node))
                        nodes.Add(_xenoArtifact.GetNodeId(node.Value.Owner));
                }
                if (entry.ArtifexiumApplied)
                    nodes.Add(Loc.GetString("advanced-node-artifexium"));

                var result = entry.UnlockedNode != null
                    ? Loc.GetString("advanced-node-success", ("node", entry.UnlockedNode))
                    : Loc.GetString("advanced-node-failure");
                AttemptList.AddChild(new Label
                {
                    Text = Loc.GetString("advanced-node-attempt",
                        ("time", entry.FinishedAt.ToString(@"hh\:mm\:ss")),
                        ("nodes", string.Join(", ", nodes)),
                        ("result", result)),
                });
            }
        }

        IEnumerable<int> highlighted;
        if (_ent.TryGetComponent<XenoArtifactUnlockingComponent>(artifact.Owner, out var attempt))
        {
            highlighted = attempt.TriggeredNodeIndexes;
            var left = Math.Max(0, (attempt.EndTime - _timing.CurTime + _meta.GetPauseTime(artifact.Owner)).TotalSeconds);
            ScannerStatus.Text = Loc.GetString("advanced-node-live", ("seconds", left.ToString("0.0")));
        }
        else if (latest != null)
        {
            highlighted = latest.TriggeredNodes;
            ScannerStatus.Text = latest.UnlockedNode != null
                ? Loc.GetString("advanced-node-success", ("node", latest.UnlockedNode))
                : Loc.GetString("advanced-node-failure");
        }
        else
        {
            ScannerStatus.Text = Loc.GetString("advanced-node-waiting");
            return;
        }

        foreach (var index in highlighted)
        {
            if (_xenoArtifact.TryGetNode((artifact.Owner, artifact.Comp), index, out var node))
                GraphControl.TriggeredNodes.Add(node.Value.Owner);
        }
    }
}
