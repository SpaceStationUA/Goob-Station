// SPDX-License-Identifier: AGPL-3.0-only

using System.Linq;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Power;
using Content.Shared.Power.EntitySystems;
using Content.Shared.Xenoarchaeology.Artifact;
using Content.Shared.Xenoarchaeology.Artifact.Components;
using Content.Shared.Xenoarchaeology.Equipment.Components;
using Robust.Shared.Network;
using Robust.Shared.Timing;
using static Content.Shared._Pirate.Xenoarchaeology.AdvancedNodeScannerComponent;

namespace Content.Shared._Pirate.Xenoarchaeology;

public sealed class AdvancedNodeScannerSystem : EntitySystem
{
    [Dependency] private readonly SharedDeviceLinkSystem _links = default!;
    [Dependency] private readonly SharedPowerReceiverSystem _power = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly SharedXenoArtifactSystem _artifacts = default!;
    [Dependency] private readonly INetManager _net = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AdvancedNodeScannerComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<AdvancedNodeScannerComponent, LinkAttemptEvent>(OnLinkAttempt);
        SubscribeLocalEvent<AdvancedNodeScannerComponent, NewLinkEvent>(OnLink);
        SubscribeLocalEvent<AdvancedNodeScannerComponent, PortDisconnectedEvent>(OnDisconnect);
        SubscribeLocalEvent<AdvancedNodeScannerComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<XenoArtifactComponent, ArtifactScanFinishedEvent>(OnScanFinished);
    }

    private void OnMapInit(Entity<AdvancedNodeScannerComponent> ent, ref MapInitEvent args)
    {
        if (_net.IsClient || !TryComp<DeviceLinkSourceComponent>(ent.Owner, out var source))
            return;

        foreach (var sink in _links.GetLinkedSinks((ent.Owner, source), SourcePort))
        {
            Connect(ent, sink);
            break;
        }

        UpdateAppearance(ent);
    }

    private void OnLinkAttempt(Entity<AdvancedNodeScannerComponent> ent, ref LinkAttemptEvent args)
    {
        if (args.SourcePort != SourcePort || args.SinkPort != SinkPort ||
            !HasComp<AdvancedNodeScannerReceiverComponent>(args.Sink))
            args.Cancel();
    }

    private void OnLink(Entity<AdvancedNodeScannerComponent> ent, ref NewLinkEvent args)
    {
        if (_net.IsServer && args.SourcePort == SourcePort && args.SinkPort == SinkPort)
            Connect(ent, args.Sink);
    }

    private void Connect(Entity<AdvancedNodeScannerComponent> ent, EntityUid analyzer)
    {
        if (!TryComp<AdvancedNodeScannerReceiverComponent>(analyzer, out var receiver))
            return;

        if (ent.Comp.AnalyzerEntity is { } previous && previous != analyzer)
            _links.RemoveSinkFromSource(ent.Owner, previous);
        if (receiver.Scanner is { } old && old != ent.Owner)
            _links.RemoveSinkFromSource(old, analyzer);

        ent.Comp.AnalyzerEntity = analyzer;
        receiver.Scanner = ent.Owner;
        Dirty(ent);
        Dirty(analyzer, receiver);
        UpdateAppearance(ent);
    }

    private void OnDisconnect(Entity<AdvancedNodeScannerComponent> ent, ref PortDisconnectedEvent args)
    {
        if (_net.IsClient || args.Port != SourcePort || ent.Comp.AnalyzerEntity != args.RemovedPortUid)
            return;

        if (TryComp<AdvancedNodeScannerReceiverComponent>(args.RemovedPortUid, out var receiver) &&
            receiver.Scanner == ent.Owner)
        {
            receiver.Scanner = null;
            Dirty(args.RemovedPortUid, receiver);
        }

        ent.Comp.AnalyzerEntity = null;
        Dirty(ent);
        UpdateAppearance(ent);
    }

    private void OnPowerChanged(Entity<AdvancedNodeScannerComponent> ent, ref PowerChangedEvent args)
        => UpdateAppearance(ent);

    private void UpdateAppearance(Entity<AdvancedNodeScannerComponent> ent)
    {
        _appearance.SetData(ent.Owner, AdvancedNodeScannerVisuals.Linked,
            ent.Comp.AnalyzerEntity != null && _power.IsPowered(ent.Owner));
    }

    public AdvancedNodeScannerComponent? GetScanner(AnalysisConsoleComponent console)
    {
        if (console.AnalyzerEntity is not { } analyzer ||
            !TryComp<AdvancedNodeScannerReceiverComponent>(analyzer, out var receiver) ||
            !TryComp<AdvancedNodeScannerComponent>(receiver.Scanner, out var scanner) ||
            scanner.AnalyzerEntity != analyzer || !_power.IsPowered(receiver.Scanner.Value))
            return null;

        return scanner;
    }

    public int ApplyBonus(AnalysisConsoleComponent console, int points)
    {
        return GetScanner(console) is { } scanner ? (int) Math.Round(points * scanner.PointMultiplier) : points;
    }

    private void OnScanFinished(Entity<XenoArtifactComponent> ent, ref ArtifactScanFinishedEvent args)
    {
        if (_net.IsClient)
            return;

        var query = EntityQueryEnumerator<AdvancedNodeScannerComponent>();
        while (query.MoveNext(out var uid, out var scanner))
        {
            if (!TryComp<ArtifactAnalyzerComponent>(scanner.AnalyzerEntity, out var analyzer) ||
                analyzer.CurrentArtifact != ent.Owner || !_power.IsPowered(uid) || !_power.IsPowered(scanner.AnalyzerEntity.Value))
                continue;

            scanner.Record(new ArtifactScanAttempt(GetNetEntity(ent.Owner),
                _timing.CurTime,
                args.Attempt.TriggeredNodeIndexes.ToArray(),
                args.Attempt.ArtifexiumApplied,
                args.UnlockedNode is { } node ? _artifacts.GetNodeId(node) : null));
            Dirty(uid, scanner);
        }
    }
}
