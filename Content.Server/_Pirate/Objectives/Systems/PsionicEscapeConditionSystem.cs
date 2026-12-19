// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server._Pirate.Objectives.Components;
using Content.Server.Objectives.Systems;
using Content.Shared._DV.Psionics.Components;
using Content.Shared._Pirate.CCVars;
using Content.Shared.Objectives.Components;
using Content.Shared.Psionics.Glimmer;
using Robust.Shared.Configuration;

namespace Content.Server._Pirate.Objectives.Systems;

/// <summary>
/// Delta-V's glimmer and psionic conditions combined with Pirate's shuttle escape check.
/// Glimmer is station-wide. Re-evaluate it at round end, never latch a previous peak.
/// </summary>
public sealed class PsionicEscapeConditionSystem : EntitySystem
{
    [Dependency] private readonly IConfigurationManager _config = default!;
    [Dependency] private readonly EscapeShuttleConditionSystem _escape = default!;
    [Dependency] private readonly GlimmerSystem _glimmer = default!;
    [Dependency] private readonly MetaDataSystem _meta = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PsionicEscapeConditionComponent, RequirementCheckEvent>(OnCheck);
        SubscribeLocalEvent<PsionicEscapeConditionComponent, ObjectiveAfterAssignEvent>(OnAssigned);
        SubscribeLocalEvent<PsionicEscapeConditionComponent, ObjectiveGetProgressEvent>(OnProgress);
    }

    private void OnCheck(Entity<PsionicEscapeConditionComponent> ent, ref RequirementCheckEvent args)
    {
        if (!_config.GetCVar(PirateVars.GlimmerEnabled) || ent.Comp.Target <= 0 || ent.Comp.Target > _glimmer.MaxGlimmer ||
            (!HasComp<PsionicComponent>(args.Mind.OwnedEntity) && !HasComp<PotentialPsionicComponent>(args.Mind.OwnedEntity)))
            args.Cancelled = true;
    }

    private void OnAssigned(Entity<PsionicEscapeConditionComponent> ent, ref ObjectiveAfterAssignEvent args)
    {
        _meta.SetEntityDescription(ent, Loc.GetString("pirate-psionic-escape-description", ("target", ent.Comp.Target)), args.Meta);
    }

    private void OnProgress(Entity<PsionicEscapeConditionComponent> ent, ref ObjectiveGetProgressEvent args)
    {
        args.Progress = 0f;
        if (!HasComp<PsionicComponent>(args.Mind.OwnedEntity) || ent.Comp.Target <= 0)
            return;

        var glimmer = Math.Min((float) _glimmer.Glimmer / ent.Comp.Target, 1f);
        args.Progress = (glimmer + _escape.GetProgress(args.MindId, args.Mind)) / 2f;
    }
}
