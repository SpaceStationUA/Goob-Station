// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Objectives.Components;
using Content.Server.Objectives.Systems;
using Content.Shared._Pirate.Objectives;
using Content.Shared._Pirate.Reputation;
using Content.Shared._Pirate.ZLevels.Core.EntitySystems;
using Content.Shared.Construction.Components;
using Content.Shared.DoAfter;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Maps;
using Content.Shared.Mind;
using Content.Shared.Objectives.Components;
using Content.Shared.Pinpointer;
using Content.Shared.Popups;
using Content.Shared.SubFloor;

namespace Content.Server._Pirate.Objectives.Systems;

/// <summary>
/// Trauma's scanalyzer and bug side jobs. Bind each issued item to one active Pirate contract
/// so a previous job, an accomplice, or a tool from a rejected job cannot grant progress.
/// </summary>
public sealed class ReconContractSystem : EntitySystem
{
    [Dependency] private readonly CESharedZLevelsSystem _zLevels = default!;
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly CodeConditionSystem _code = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ReconContractComponent, RequirementCheckEvent>(OnCheck);
        SubscribeLocalEvent<ReconContractComponent, ContractTakenEvent>(OnTaken);
        SubscribeLocalEvent<ReconContractComponent, ContractFailedEvent>(OnFailed);
        SubscribeLocalEvent<StealTargetComponent, InteractUsingEvent>(OnInteract);
        SubscribeLocalEvent<ReconToolComponent, ReconScanDoAfterEvent>(OnScan);
        SubscribeLocalEvent<ReconToolComponent, AnchorStateChangedEvent>(OnAnchorStateChanged);
        SubscribeLocalEvent<ReconToolComponent, UserAnchoredEvent>(OnAnchor);
    }

    private void OnCheck(Entity<ReconContractComponent> ent, ref RequirementCheckEvent args)
    {
        if (args.Cancelled)
            return;

        if (args.Mind.OwnedEntity is not { } body || Transform(body).MapUid == null)
        {
            args.Cancelled = true;
            return;
        }

        var coverage = _zLevels.GetGridCoverage(body);
        if (ent.Comp.ScanTarget is { } group)
        {
            var targets = EntityQueryEnumerator<StealTargetComponent, TransformComponent>();
            while (targets.MoveNext(out var uid, out var target, out var transform))
            {
                if (target.StealGroup == group && _zLevels.IsInCoverage(coverage, uid, transform))
                    return;
            }
        }
        else if (ent.Comp.OfficeBeacon is { } beacon)
        {
            // Pirate has no Trauma areas. Use original, anchored office beacons, not their editable labels.
            var beacons = EntityQueryEnumerator<NavMapBeaconComponent, TransformComponent>();
            while (beacons.MoveNext(out var uid, out _, out var transform))
            {
                if (transform.Anchored && transform.GridUid != null && Prototype(uid)?.ID == beacon.Id &&
                    _zLevels.IsInCoverage(coverage, uid, transform))
                {
                    ent.Comp.Office = transform.Coordinates;
                    return;
                }
            }
        }

        args.Cancelled = true;
    }

    private void OnTaken(Entity<ReconContractComponent> ent, ref ContractTakenEvent args)
    {
        if (ent.Comp.Tool != null || args.Mind.Comp.OwnedEntity is not { } mob)
            return;

        var tool = SpawnNextToOrDrop(ent.Comp.ScanTarget != null ? "SyndicateScanalyzer" : "SyndicateBug", mob);
        ent.Comp.Tool = tool;
        ent.Comp.Agent = args.Mind.Owner;
        Comp<ReconToolComponent>(tool).Contract = ent.Owner;
        _hands.PickupOrDrop(mob, tool);
    }

    private void OnFailed(Entity<ReconContractComponent> ent, ref ContractFailedEvent args)
    {
        ent.Comp.Agent = null;
        if (ent.Comp.Tool is { } tool)
            QueueDel(tool);
    }

    private Entity<ReconContractComponent>? GetActiveJob(Entity<ReconToolComponent> tool, EntityUid user)
    {
        if (tool.Comp.Contract is not { } objective ||
            !TryComp<ReconContractComponent>(objective, out var job) ||
            job.Tool != tool.Owner || !_minds.TryGetMind(user, out var mindId, out var mind) ||
            job.Agent != mindId || mind.OwnedEntity != user ||
            !mind.Objectives.Contains(objective) || _code.IsCompleted(objective))
            return null;

        return (objective, job);
    }

    private void OnInteract(Entity<StealTargetComponent> target, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<ReconToolComponent>(args.Used, out var tool) ||
            GetActiveJob((args.Used, tool), args.User) is not { } job ||
            job.Comp.ScanTarget != target.Comp.StealGroup)
            return;

        args.Handled = _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, args.User, tool.ScanDuration,
            new ReconScanDoAfterEvent(), args.Used, target.Owner, args.Used)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            NeedHand = true,
            BreakOnDropItem = true,
            BreakOnHandChange = true,
            DuplicateCondition = DuplicateConditions.SameEvent,
        });
    }

    private void OnScan(Entity<ReconToolComponent> tool, ref ReconScanDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || args.Target is not { } target ||
            GetActiveJob(tool, args.User) is not { } job || _hands.GetActiveItem(args.User) != tool.Owner ||
            !TryComp<StealTargetComponent>(target, out var steal) || job.Comp.ScanTarget != steal.StealGroup ||
            !_interaction.InRangeAndAccessible(args.User, target))
            return;

        args.Handled = true;
        _code.SetCompleted(job.Owner);
        _popup.PopupEntity(Loc.GetString("pirate-recon-scanned"), args.User, args.User);
        QueueDel(tool.Owner);
    }

    private void OnAnchorStateChanged(Entity<ReconToolComponent> tool, ref AnchorStateChangedEvent args)
    {
        if (args.Detaching || !HasComp<AnchorableComponent>(tool))
            return;

        // A permanent SubFloorHide would also prevent mounting the bug on top of a finished floor.
        if (!args.Anchored)
        {
            RemComp<SubFloorHideComponent>(tool);
            return;
        }

        if (_turf.GetTileRef(args.Transform.Coordinates) is { } tile &&
            _turf.GetContentTileDefinition(tile).IsSubFloor)
            EnsureComp<SubFloorHideComponent>(tool);
    }

    private void OnAnchor(Entity<ReconToolComponent> tool, ref UserAnchoredEvent args)
    {
        if (GetActiveJob(tool, args.User) is not { } job || job.Comp.Office is not { } office)
            return;

        var transform = Transform(tool);
        if (!transform.Anchored || transform.GridUid != office.EntityId ||
            !_interaction.InRangeUnobstructed(tool.Owner, office, range: 2f))
        {
            _popup.PopupEntity(Loc.GetString("pirate-recon-wrong-office"), tool.Owner, args.User);
            return;
        }

        _code.SetCompleted(job.Owner);
        _popup.PopupEntity(Loc.GetString("pirate-recon-installed"), tool.Owner, args.User);
    }
}
