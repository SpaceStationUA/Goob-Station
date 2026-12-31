// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Examine;
using Content.Shared.Verbs;
using Robust.Shared.Utility;
using Robust.Shared.Timing;

namespace Content.Shared._Lavaland.Legion;

public sealed class LegionCoreExamineSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<StabilizableCoreComponent, ExaminedEvent>(OnCoreExamined);
        SubscribeLocalEvent<CoreStabilizerComponent, ExaminedEvent>(OnStabilizerExamined);
        SubscribeLocalEvent<LegionCoreHealComponent, GetVerbsEvent<ExamineVerb>>(OnGetHelpVerb);
    }

    private void OnGetHelpVerb(Entity<LegionCoreHealComponent> ent, ref GetVerbsEvent<ExamineVerb> args)
    {
        if (!args.CanInteract || !args.CanAccess)
            return;

        var msg = new FormattedMessage();
        var keys = new[]
        {
            "legion-core-help-heal",
            "legion-core-help-destroyed",
            "legion-core-help-decay",
            "legion-core-help-tolerance",
            "legion-core-help-ooc",
            "legion-core-help-legend",
        };

        for (var i = 0; i < keys.Length; i++)
        {
            if (i > 0)
                msg.PushNewline();

            msg.AddMarkupOrThrow(Loc.GetString(keys[i]));
        }

        _examine.AddDetailedExamineVerb(args, ent.Comp, msg,
            Loc.GetString("legion-core-help-verb"),
            "/Textures/Interface/VerbIcons/information.svg.192dpi.png",
            Loc.GetString("legion-core-help-hover"));
    }

    private void OnCoreExamined(Entity<StabilizableCoreComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        if (ent.Comp.Stabilized)
        {
            args.PushMarkup(Loc.GetString("legion-core-examine-stabilized"));
            return;
        }

        var left = ent.Comp.DecayAt - _timing.CurTime;
        var minutes = Math.Max(1, (int) Math.Ceiling(left.TotalMinutes));
        args.PushMarkup(Loc.GetString("legion-core-examine-unstable", ("minutes", minutes)));
    }

    private void OnStabilizerExamined(Entity<CoreStabilizerComponent> ent, ref ExaminedEvent args)
    {
        if (!args.IsInDetailsRange)
            return;

        args.PushMarkup(Loc.GetString(ent.Comp.Used
            ? "core-stabilizer-examine-used"
            : "core-stabilizer-examine-full"));
    }
}
