// SPDX-License-Identifier: AGPL-3.0-only
// Adapted from https://github.com/DeltaV-Station/Delta-v/tree/efd5d2709dd66bf9174b4f9bacb5bc78c0d2ec63

using Content.Goobstation.Common.Paper;
using Content.Server._DV.Paper;
using Content.Server.Forensics;
using Content.Server.Objectives.Systems;
using Content.Shared.Body.Components;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;
using Content.Shared.Mind;
using Content.Shared.NPC.Prototypes;
using Content.Shared.NPC.Systems;
using Content.Shared.Objectives.Components;
using Content.Shared.Popups;
using Content.Shared.Roles;
using Content.Shared.Roles.Components;
using Content.Shared.Whitelist;
using Robust.Shared.Prototypes;

namespace Content.Server._Pirate.Visitors;

[RegisterComponent]
public sealed partial class RecruiterRoleComponent : BaseMindRoleComponent;

[RegisterComponent]
public sealed partial class RecruitingConditionComponent : Component
{
    [DataField]
    public HashSet<EntityUid> RecruitedMinds = new();
}

[RegisterComponent]
public sealed partial class RecruiterPenComponent : Component
{
    [DataField]
    public EntityUid? RecruiterMind;

    [DataField]
    public EntityUid? Donor;

    [DataField(required: true)]
    public EntProtoId Currency;

    [DataField(required: true)]
    public EntityWhitelist Blacklist = new();

    [DataField(required: true)]
    public List<ProtoId<NpcFactionPrototype>> FactionBlacklist = new();
}

public sealed class RecruiterPenSystem : EntitySystem
{
    [Dependency] private readonly SharedMindSystem _mind = default!;
    [Dependency] private readonly SharedRoleSystem _roles = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly NpcFactionSystem _faction = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly SolutionTransferSystem _transfer = default!;
    [Dependency] private readonly ForensicsSystem _forensics = default!;
    [Dependency] private readonly NumberObjectiveSystem _number = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RecruiterPenComponent, HandSelectedEvent>(OnSelected);
        SubscribeLocalEvent<RecruiterPenComponent, UseInHandEvent>(OnPrick);
        SubscribeLocalEvent<RecruiterPenComponent, SignAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<RecruiterPenComponent, SignSuccessfulEvent>(OnSigned);
        SubscribeLocalEvent<RecruitingConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    private void OnSelected(EntityUid uid, RecruiterPenComponent pen, HandSelectedEvent args)
    {
        if (pen.RecruiterMind != null || !_mind.TryGetMind(args.User, out var mind, out _)
            || !_roles.MindHasRole<RecruiterRoleComponent>(mind))
            return;

        pen.RecruiterMind = mind;
        _popup.PopupEntity(Loc.GetString("recruiter-pen-bound"), args.User, args.User);
    }

    private bool CanRecruit(RecruiterPenComponent pen, EntityUid user)
    {
        if (pen.RecruiterMind is not { } recruiter || !Exists(recruiter))
        {
            _popup.PopupEntity(Loc.GetString("recruiter-pen-locked"), user, user);
            return false;
        }

        if (!_mind.TryGetMind(user, out var mind, out _) || mind == recruiter
            || _whitelist.IsValid(pen.Blacklist, user) || _faction.IsMemberOfAny(user, pen.FactionBlacklist)
            || !_mind.TryGetObjectiveComp<RecruitingConditionComponent>(recruiter, out var objective, null))
        {
            _popup.PopupEntity(Loc.GetString("recruiter-pen-forbidden"), user, user);
            return false;
        }

        if (!objective.RecruitedMinds.Contains(mind))
            return true;

        _popup.PopupEntity(Loc.GetString("recruiter-pen-duplicate"), user, user);
        return false;
    }

    private void OnPrick(EntityUid uid, RecruiterPenComponent pen, UseInHandEvent args)
    {
        if (args.Handled || pen.RecruiterMind == null)
            return;

        args.Handled = true;
        var user = args.User;
        if (!_solutions.TryGetSolution(uid, "blood", out var dest, out var solution))
            return;

        // A candidate can walk away after filling the pen. Only its owner can discard the sample.
        if (solution.Volume > 0 && _mind.TryGetMind(user, out var owner, out _) && owner == pen.RecruiterMind)
        {
            _solutions.RemoveAllSolution(dest.Value);
            pen.Donor = null;
            _popup.PopupEntity(Loc.GetString("recruiter-pen-cleared"), user, user);
            return;
        }

        if (!CanRecruit(pen, user))
            return;

        if (solution.Volume > 0)
        {
            _popup.PopupEntity(Loc.GetString("recruiter-pen-prick-full"), user, user);
            return;
        }

        var amount = solution.AvailableVolume;
        if (CompOrNull<BloodstreamComponent>(user)?.BloodSolution is not { } blood
            || blood.Comp.Solution.Volume < amount
            || _transfer.Transfer(new SolutionTransferData(user, user, blood, uid, dest.Value, amount)) != amount)
        {
            _popup.PopupEntity(Loc.GetString("recruiter-pen-no-blood"), user, user);
            return;
        }

        pen.Donor = user;
        _forensics.TransferDna(uid, user, canDnaBeCleaned: false);
        _popup.PopupEntity(Loc.GetString("recruiter-pen-pricked"), user, user, PopupType.LargeCaution);
    }

    private void OnAttempt(Entity<RecruiterPenComponent> ent, ref SignAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        args.Cancelled = true;
        if (!CanRecruit(ent.Comp, args.User))
            return;

        if (ent.Comp.Donor != args.User
            || !_solutions.TryGetSolution(ent.Owner, "blood", out _, out var solution)
            || solution.AvailableVolume > 0)
        {
            _popup.PopupEntity(Loc.GetString("recruiter-pen-empty"), args.User, args.User);
            return;
        }

        args.Cancelled = false;
    }

    private void OnSigned(Entity<RecruiterPenComponent> ent, ref SignSuccessfulEvent args)
    {
        // The paper can still reject a signature after SignAttemptEvent.
        if (ent.Comp.Donor != args.User || ent.Comp.RecruiterMind is not { } recruiter
            || !_mind.TryGetMind(args.User, out var mind, out _)
            || !_mind.TryGetObjectiveComp<RecruitingConditionComponent>(recruiter, out var objective, null)
            || !_solutions.TryGetSolution(ent.Owner, "blood", out var solution)
            || !objective.RecruitedMinds.Add(mind))
            return;

        _solutions.RemoveAllSolution(solution.Value);
        ent.Comp.Donor = null;
        _hands.PickupOrDrop(args.User, SpawnAtPosition(ent.Comp.Currency, Transform(args.User).Coordinates), dropNear: true);
        _popup.PopupEntity(Loc.GetString("recruiter-pen-reward"), args.User, args.User);
    }

    private void OnProgress(Entity<RecruitingConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = Math.Min(1f, ent.Comp.RecruitedMinds.Count / (float) Math.Max(1, _number.GetTarget(ent)));
    }
}
