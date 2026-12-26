// SPDX-FileCopyrightText: 2026 Pirate
//
// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Mind;
using Content.Server.Polymorph.Components;
using Content.Server.Polymorph.Systems;
using Content.Server.Popups;
using Content.Shared._Pirate.EntityEffects.Effects;
using Content.Shared.EntityEffects;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.Mobs.Systems;
using Content.Shared.Polymorph;
using Content.Shared.Popups;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Bitrunning;

public sealed class PirateGondolaMutationSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly MindSystem _mind = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly PolymorphSystem _polymorph = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    private TimeSpan _nextUpdate;
    private const string GondolaMobProto = "PirateGondola";

    private static readonly string[] StageLocKeys =
    {
        "pirate-gondola-mutation-stage-1",
        "pirate-gondola-mutation-stage-2",
        "pirate-gondola-mutation-stage-3",
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<PirateBitrunningCombatantComponent, EntityEffectEvent<PirateGondolaMutation>>(OnMutationEffect);
    }

    private void OnMutationEffect(Entity<PirateBitrunningCombatantComponent> ent, ref EntityEffectEvent<PirateGondolaMutation> args)
    {
        if (!_mobState.IsAlive(ent.Owner) || !_mind.TryGetMind(ent.Owner, out _, out _))
            return;

        if (HasComp<PirateGondolaMutationComponent>(ent.Owner) || HasComp<PolymorphedEntityComponent>(ent.Owner))
            return;

        var comp = AddComp<PirateGondolaMutationComponent>(ent.Owner);
        comp.StartTime = _timing.CurTime;
        comp.TransformTime = comp.StartTime + args.Effect.GradualDuration;
        comp.EndTime = comp.StartTime + args.Effect.Duration;
        comp.NextStageTime = comp.StartTime;
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        if (curTime < _nextUpdate)
            return;

        _nextUpdate = curTime + TimeSpan.FromMilliseconds(250);
        var query = EntityQueryEnumerator<PirateGondolaMutationComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (TerminatingOrDeleted(uid)
                || !_mobState.IsAlive(uid)
                || !_mind.TryGetMind(uid, out _, out _))
            {
                RemCompDeferred<PirateGondolaMutationComponent>(uid);
                continue;
            }

            if (curTime >= comp.TransformTime)
            {
                TransformIntoGondola(uid, comp);
                continue;
            }

            if (comp.Stage >= StageLocKeys.Length || curTime < comp.NextStageTime)
                continue;

            _popup.PopupEntity(Loc.GetString(StageLocKeys[comp.Stage]), uid, uid, PopupType.Small);
            comp.Stage++;

            if (comp.Stage < StageLocKeys.Length && comp.TransformTime > comp.StartTime)
            {
                var delayTicks = (comp.TransformTime - comp.StartTime).Ticks;
                comp.NextStageTime = comp.StartTime + TimeSpan.FromTicks(delayTicks * comp.Stage / StageLocKeys.Length);
            }
        }
    }

    private void TransformIntoGondola(EntityUid uid, PirateGondolaMutationComponent comp)
    {
        var remaining = comp.EndTime - _timing.CurTime;
        if (remaining <= TimeSpan.Zero)
        {
            RemCompDeferred<PirateGondolaMutationComponent>(uid);
            return;
        }

        var config = new PolymorphConfiguration
        {
            Entity = GondolaMobProto,
            Duration = Math.Max(1, (int) Math.Ceiling(remaining.TotalSeconds)),
            Forced = true,
            Inventory = PolymorphInventoryChange.Drop,
            RevertOnCrit = true,
            RevertOnDeath = true,
            RevertOnDelete = true,
            TransferName = false,
            TransferHumanoidAppearance = false,
            PolymorphPopup = null,
            ExitPolymorphPopup = null,
            ShowPopup = false,
        };

        var child = _polymorph.PolymorphEntity(uid, config);
        RemCompDeferred<PirateGondolaMutationComponent>(uid);

        if (child is not { } gondola)
            return;

        _popup.PopupEntity(Loc.GetString("pirate-gondola-mutation-complete"), gondola, gondola, PopupType.Medium);
    }
}
