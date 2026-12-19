// SPDX-FileCopyrightText: 2024-2026 Starlight contributors (Quietly12, #6649)
// SPDX-License-Identifier: MIT

using System.Numerics;
using Content.Server.Administration.Logs;
using Content.Server.GameTicking;
using Content.Server.GameTicking.Rules.Components;
using Content.Server.Popups;
using Content.Server.Station.Components;
using Content.Shared._Pirate.Computers.TacticalPlanning;
using Content.Shared.Database;
using Content.Shared.Emag.Systems;
using Content.Shared.Pinpointer;
using Content.Shared.Station;
using Content.Shared._Pirate.ZLevels.Core.Components;
using Content.Shared.Access.Systems;
using Content.Server.Power.EntitySystems;
using Robust.Server.GameObjects;
using Robust.Shared.Map.Components;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Computers.TacticalPlanning;

/// <summary>
/// Keeps annotations server-side and sends snapshots/deltas only to viewers of this console.
/// </summary>
public sealed partial class TacticalPlanningConsoleSystem : EntitySystem
{
    private const int MaxViewers = 16;
    private static readonly TimeSpan SubmissionInterval = TimeSpan.FromMilliseconds(200);

    [Dependency] private AccessReaderSystem _access = default!;
    [Dependency] private UserInterfaceSystem _ui = default!;
    [Dependency] private IGameTiming _timing = default!;
    [Dependency] private GameTicker _gameTicker = default!;
    [Dependency] private SharedStationSystem _station = default!;
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private EmagSystem _emag = default!;
    [Dependency] private PopupSystem _popup = default!;
    [Dependency] private IAdminLogManager _adminLog = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TacticalPlanningConsoleComponent, GotEmaggedEvent>(OnEmagged);
        SubscribeLocalEvent<TacticalPlanningConsoleComponent, MapInitEvent>(OnMapInit);
        Subs.BuiEvents<TacticalPlanningConsoleComponent>(TacticalPlanningConsoleUiKey.Key, subs =>
        {
            subs.Event<BoundUIOpenedEvent>(OnOpened);
            subs.Event<BoundUIClosedEvent>(OnClosed);
            subs.Event<TacticalPlanRequestSnapshotMessage>(OnRequestSnapshot);
            subs.Event<TacticalPlanAddAnnotationMessage>(OnAddAnnotation);
            subs.Event<TacticalPlanEraseAnnotationMessage>(OnEraseAnnotation);
            subs.Event<TacticalPlanResetMessage>(OnReset);
        });
    }
    private void OnEmagged(Entity<TacticalPlanningConsoleComponent> ent, ref GotEmaggedEvent args)
    {
        if (!HasComp<NukeopsStationMapComponent>(ent)
            || !_emag.CompareFlag(args.Type, EmagType.Interaction)
            || _emag.CheckFlag(ent, EmagType.Interaction))
            return;

        args.Handled = true;
        // EmagSystem records the flag after this event returns; notify existing viewers now.
        SendToViewers(ent.Owner, ent.Comp, new TacticalPlanIconsUnlockedMessage());
    }

    private void OnMapInit(Entity<TacticalPlanningConsoleComponent> ent, ref MapInitEvent args)
        => UpdateTarget(ent);

    /// <summary>
    /// Recheck the map target after initialization because consoles can move and nukie rules can start later.
    /// </summary>
    private void UpdateTarget(Entity<TacticalPlanningConsoleComponent> ent)
    {
        if (!TryComp<StationMapComponent>(ent, out var map))
            return;

        var grid = HasComp<NukeopsStationMapComponent>(ent)
            ? GetNukeopsTargetGrid()
            : Transform(ent).GridUid;
        if (map.TargetGrid == grid)
            return;

        map.TargetGrid = grid;
        Dirty(ent.Owner, map);
    }

    /// <summary>
    /// Without an active nukie rule, use a main grid on the round's map so a spawned base does not show an auxiliary grid.
    /// </summary>
    private EntityUid? GetNukeopsTargetGrid()
    {
        foreach (var rule in _gameTicker.GetActiveGameRules())
        {
            if (TryComp<NukeopsRuleComponent>(rule, out var nukeopsRule) && nukeopsRule.TargetStation != null)
                return _station.GetLargestGrid((nukeopsRule.TargetStation.Value, null));
        }

        // Pirate has a single station grid collection, including auxiliary shuttles.
        EntityUid? fallbackGrid = null;
        var largest = -1f;
        foreach (var station in _station.GetStations())
        {
            if (!HasComp<StationEventEligibleComponent>(station)
                || _station.GetLargestGrid((station, null)) is not { } grid
                || !TryComp<MapGridComponent>(grid, out var comp))
                continue;

            var size = comp.LocalAABB.Size.LengthSquared();
            if (size > largest)
            {
                largest = size;
                fallbackGrid = grid;
            }
        }

        return fallbackGrid;
    }

    private void OnOpened(EntityUid uid, TacticalPlanningConsoleComponent component, BoundUIOpenedEvent args)
        => TryRegisterViewer(uid, component, args.Actor);

    private void OnClosed(EntityUid uid, TacticalPlanningConsoleComponent component, BoundUIClosedEvent args)
    {
        component.Viewers.Remove(args.Actor);
        component.Watching.Remove(args.Actor);
        component.LastSnapshot.Remove(args.Actor);
        // A quick reopen must not bypass the per-player edit interval.
        if (component.LastSubmission.TryGetValue(args.Actor, out var last)
            && _timing.CurTime - last >= SubmissionInterval)
            component.LastSubmission.Remove(args.Actor);
        component.LastRejectionNotice.Remove(args.Actor);
    }

    /// <summary>
    /// A matching cache token lets returning viewers receive only changes; a mismatch forces a full plan to prevent stale ink.
    /// </summary>
    private void OnRequestSnapshot(EntityUid uid, TacticalPlanningConsoleComponent component, TacticalPlanRequestSnapshotMessage args)
    {
        if (args.Actor is not { Valid: true } actor || !TryRegisterViewer(uid, component, actor))
            return;

        // Recheck without polling: nukie rules may start late, and a regular console may move grids.
        UpdateTarget((uid, component));
        if (!TryComp<StationMapComponent>(uid, out var map) || map.TargetGrid is not { } root)
            return;

        // Reject requests for any grid outside the console's target Z-network.
        var grid = args.Grid is { } requested ? GetEntity(requested) : root;
        if (!IsCurrentDeck(root, grid))
            return;

        var now = _timing.CurTime;
        if (component.LastSnapshot.TryGetValue(actor, out var last) && now - last < SubmissionInterval)
            return;
        component.LastSnapshot[actor] = now;

        if (!component.Decks.TryGetValue(grid, out var deck))
            component.Decks[grid] = deck = new TacticalPlanDeck(grid);
        component.Watching[actor] = deck;
        var color = component.PlayerColors[actor];

        // A previously opened client only needs the difference from the current plan.
        // Never trust an unbounded list supplied by a client.
        var full = args.CacheToken != deck.CacheToken || args.KnownIds == null
            || args.KnownIds.Count > component.MaxAnnotations;
        var known = full ? null : new HashSet<int>(args.KnownIds!);
        var annotations = new List<TacticalPlanAnnotation>();
        var removed = new List<int>();
        if (full)
        {
            annotations.AddRange(deck.Annotations);
        }
        else
        {
            foreach (var annotation in deck.Annotations)
            {
                if (!known!.Remove(annotation.Id))
                    annotations.Add(annotation);
            }

            removed.AddRange(known!);
        }

        _ui.ServerSendUiMessage(uid, TacticalPlanningConsoleUiKey.Key,
            new TacticalPlanSnapshotMessage(args.RequestId, deck.CacheToken, full, annotations, removed, color,
                IsFull(component, deck), HasComp<NukeopsStationMapComponent>(uid), IconsUnlocked(uid)), actor);
    }

    private bool IsCurrentDeck(EntityUid root, EntityUid grid)
        => HasComp<MapGridComponent>(grid) && (grid == root
            || TryComp<CEZLinkedGridComponent>(root, out var linked) && linked.PeerGrids.ContainsValue(grid));

    private TacticalPlanDeck? GetWatchedDeck(EntityUid uid, TacticalPlanningConsoleComponent component,
        EntityUid actor, string token)
    {
        if (!component.Watching.TryGetValue(actor, out var deck) || deck.CacheToken != token)
            return null;

        // Consoles can move or lose a linked deck between the snapshot and an edit.
        UpdateTarget((uid, component));
        if (TryComp<StationMapComponent>(uid, out var map) && map.TargetGrid is { } root
            && IsCurrentDeck(root, deck.Grid))
            return deck;

        component.Watching.Remove(actor);
        return null;
    }

    /// <summary>
    /// Only server-accepted ink becomes persistent or visible to other viewers; reject invalid and over-budget drawings first.
    /// </summary>
    private void OnAddAnnotation(EntityUid uid, TacticalPlanningConsoleComponent component, TacticalPlanAddAnnotationMessage args)
    {
        if (args.Actor is not { Valid: true } actor || !TryRegisterViewer(uid, component, actor)
            || GetWatchedDeck(uid, component, actor, args.Token) is not { } deck)
            return;

        // Picker movement stays client-side; validate and save its color only with an accepted drawing.
        if (!TacticalPlanDrawingValidation.TryValidate(args.Kind, args.Points, args.Color, out var color, args.Icon)
            || (args.Kind == TacticalPlanAnnotationKind.Icon && !IconsUnlocked(uid)))
            return;

        if (IsFull(component, deck) || deck.TotalPoints + args.Points.Count > component.MaxTotalPoints)
        {
            if (!IsFull(component, deck))
            {
                // A stroke may not fit in the remaining point budget even before it reaches
                // exactly zero. Treat that rejection as full so viewers can reset the plan.
                deck.CapacityReached = true;
                SendToViewers(uid, component, new TacticalPlanCapacityReachedMessage(), deck);
            }

            RejectDrawing(uid, component, actor, Loc.GetString("tactical-planning-console-plan-full-rejection"));
            return;
        }

        if (!CanSubmit(component, actor))
        {
            RejectDrawing(uid, component, actor, Loc.GetString("tactical-planning-console-rate-limit-rejection"));
            return;
        }

        if (args.Kind != TacticalPlanAnnotationKind.Icon)
            component.PlayerColors[actor] = color;
        var annotation = new TacticalPlanAnnotation(deck.NextAnnotationId++, args.Kind, color,
            new List<Vector2>(args.Points), MetaData(actor).EntityName, args.Icon);
        deck.Annotations.Add(annotation);
        deck.TotalPoints += annotation.Points.Count;
        SendToViewers(uid, component, new TacticalPlanAnnotationAddedMessage(annotation, IsFull(component, deck)), deck);
    }

    private void OnEraseAnnotation(EntityUid uid, TacticalPlanningConsoleComponent component, TacticalPlanEraseAnnotationMessage args)
    {
        if (args.Actor is not { Valid: true } actor || !TryRegisterViewer(uid, component, actor)
            || GetWatchedDeck(uid, component, actor, args.Token) is not { } deck)
            return;

        var index = deck.Annotations.FindIndex(annotation => annotation.Id == args.Id);
        if (index < 0)
            return;

        if (!CanSubmit(component, actor))
            return;

        deck.TotalPoints -= deck.Annotations[index].Points.Count;
        deck.Annotations.RemoveAt(index);
        deck.CapacityReached = false;
        SendToViewers(uid, component, new TacticalPlanAnnotationErasedMessage(args.Id, IsFull(component, deck)), deck);
    }

    private void OnReset(EntityUid uid, TacticalPlanningConsoleComponent component, TacticalPlanResetMessage args)
    {
        if (args.Actor is not { Valid: true } actor || !TryRegisterViewer(uid, component, actor)
            || GetWatchedDeck(uid, component, actor, args.Token) is not { } deck
            || !IsFull(component, deck))
            return;

        var count = deck.Annotations.Count;
        deck.Annotations.Clear();
        deck.TotalPoints = 0;
        deck.CapacityReached = false;
        _adminLog.Add(LogType.Action, LogImpact.High,
            $"{ToPrettyString(actor):player} reset {ToPrettyString(uid):entity}'s tactical plan, clearing {count} annotations.");
        SendToViewers(uid, component, new TacticalPlanClearedMessage(), deck);
    }

    private static bool IsFull(TacticalPlanningConsoleComponent component, TacticalPlanDeck deck) =>
        deck.CapacityReached || deck.Annotations.Count >= component.MaxAnnotations
            || deck.TotalPoints >= component.MaxTotalPoints;

    private bool IconsUnlocked(EntityUid uid) =>
        HasComp<NukeopsStationMapComponent>(uid) && _emag.CheckFlag(uid, EmagType.Interaction);

    private bool TryRegisterViewer(EntityUid uid, TacticalPlanningConsoleComponent component, EntityUid actor)
    {
        // The engine's open UI state is the authority. A missed snapshot must not leave an
        // otherwise valid viewer permanently unable to submit annotations.
        if (!CanView(uid, actor))
            return false;

        component.Viewers.RemoveWhere(viewer => !_ui.IsUiOpen(uid, TacticalPlanningConsoleUiKey.Key, viewer));
        if (!component.Viewers.Contains(actor) && component.Viewers.Count >= MaxViewers)
        {
            _popup.PopupEntity(Loc.GetString("tactical-planning-console-viewer-capacity"), uid, actor);
            _ui.CloseUi(uid, TacticalPlanningConsoleUiKey.Key, actor);
            return false;
        }

        component.Viewers.Add(actor);
        if (!component.PlayerColors.ContainsKey(actor))
            component.PlayerColors[actor] = Color.FromHsv(new Vector4(_random.NextFloat(), 0.8f, 0.9f, 1f));

        return true;
    }

    private void RejectDrawing(EntityUid uid, TacticalPlanningConsoleComponent component, EntityUid actor, string reason)
    {
        // Rejections are user-visible, but should not themselves become a message flood.
        var now = _timing.CurTime;
        if (component.LastRejectionNotice.TryGetValue(actor, out var last) && now - last < TimeSpan.FromSeconds(1))
            return;

        component.LastRejectionNotice[actor] = now;
        _ui.ServerSendUiMessage(uid, TacticalPlanningConsoleUiKey.Key,
            new TacticalPlanDrawingRejectedMessage(reason), actor);
    }

    private bool CanSubmit(TacticalPlanningConsoleComponent component, EntityUid actor)
    {
        // Bound each player to one edit per 200 ms, then share a 12-edit/second token
        // bucket across this console. Both budgets update only when an edit is attempted.
        var now = _timing.CurTime;
        if (component.LastSubmission.TryGetValue(actor, out var last) && now - last < SubmissionInterval)
            return false;

        // A small burst is fine, but one console cannot produce an unbounded stream of deltas.
        var elapsed = Math.Max(0d, (now - component.LastBudgetUpdate).TotalSeconds);
        component.SubmissionTokens = MathF.Min(5f, component.SubmissionTokens + ((float) elapsed * 12f));
        component.LastBudgetUpdate = now;
        if (component.SubmissionTokens < 1f)
            return false;

        component.SubmissionTokens -= 1f;
        component.LastSubmission[actor] = now;
        return true;
    }

    private bool CanView(EntityUid uid, EntityUid actor)
        => _ui.IsUiOpen(uid, TacticalPlanningConsoleUiKey.Key, actor)
           && this.IsPowered(uid, EntityManager) && _access.IsAllowed(actor, uid);

    private void SendToViewers(EntityUid uid, TacticalPlanningConsoleComponent component,
        BoundUserInterfaceMessage message, TacticalPlanDeck? deck = null)
    {
        component.Viewers.RemoveWhere(viewer => !CanView(uid, viewer));
        foreach (var viewer in component.Viewers)
        {
            if (deck == null || component.Watching.GetValueOrDefault(viewer) == deck)
                _ui.ServerSendUiMessage(uid, TacticalPlanningConsoleUiKey.Key, message, viewer);
        }
    }
}
