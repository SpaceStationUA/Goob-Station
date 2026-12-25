// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._Pirate.Lockpicking;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Popups;
using Robust.Server.Audio;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// Lets players open some of the locked storage without having access to it.
/// </summary>
public sealed class LockpickSystem : EntitySystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly LockSystem _lock = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LockpickComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<LockpickComponent, LockpickDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<LockpickableComponent, ExaminedEvent>(OnExamined);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ActiveLockpickComponent, LockpickComponent>();
        while (query.MoveNext(out var uid, out var active, out var pick))
        {
            // The do-after raises no event if its user is gone.
            if (!_doAfter.IsRunning(active.DoAfter) || TerminatingOrDeleted(active.Target))
            {
                RemCompDeferred<ActiveLockpickComponent>(uid);
                continue;
            }

            if (_timing.CurTime < active.NextEffect)
                continue;

            active.NextEffect = _timing.CurTime + pick.EffectInterval;
            _audio.PlayPvs(pick.Sound, active.Target);
            if (pick.Effect is { } effect)
                Spawn(effect, Transform(active.Target).Coordinates);
        }
    }

    private void OnAfterInteract(Entity<LockpickComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target || !_lock.IsLocked(target) ||
            EntityManager.IsQueuedForDeletion(ent))
            return;

        args.Handled = true;

        if (!TryComp<LockpickableComponent>(target, out var pickable) ||
            pickable.Tier == LockpickTier.None ||
            pickable.Tier > ent.Comp.Tier)
        {
            _popup.PopupEntity(Loc.GetString("lockpick-too-complex", ("target", target)), target, args.User);
            return;
        }

        // The previous user may have handed the lockpick over without their attempt having noticed it yet.
        if (TryComp<ActiveLockpickComponent>(ent, out var previous) && previous.DoAfter.Uid != args.User)
            _doAfter.Cancel(previous.DoAfter);

        var delay = pickable.Delay ?? ent.Comp.Delay;
        var doAfter = new DoAfterArgs(EntityManager, args.User, delay, new LockpickDoAfterEvent(), ent, target, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            // One lockpick works on one lock at a time, whichever lock it is.
            DuplicateCondition = DuplicateConditions.SameTool | DuplicateConditions.SameEvent,
        };

        if (!_doAfter.TryStartDoAfter(doAfter, out var id))
            return;

        var active = EnsureComp<ActiveLockpickComponent>(ent);
        active.DoAfter = id.Value;
        active.Target = target;
        active.NextEffect = _timing.CurTime;

        _popup.PopupEntity(Loc.GetString("lockpick-start", ("target", target)), target, args.User);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} started picking the lock of {ToPrettyString(target):target} with {ToPrettyString(ent.Owner):tool}");
    }

    private void OnDoAfter(Entity<LockpickComponent> ent, ref LockpickDoAfterEvent args)
    {
        if (TryComp<ActiveLockpickComponent>(ent, out var active))
        {
            // An outdated attempt must not touch the current one.
            if (active.DoAfter != args.DoAfter.Id)
                return;

            RemComp<ActiveLockpickComponent>(ent);
        }

        // Already used up by another attempt in this tick.
        if (EntityManager.IsQueuedForDeletion(ent))
            return;

        // Someone else may have opened the lock in the meantime.
        if (args.Cancelled || args.Handled || args.Target is not { } target ||
            !TryComp<LockpickableComponent>(target, out var pickable) || !_lock.IsLocked(target))
            return;

        args.Handled = true;
        pickable.HasTraces |= ent.Comp.LeavesTraces;

        var success = _random.Prob(ent.Comp.SuccessChance);
        if (success)
            _lock.Unlock(target, null);

        _popup.PopupEntity(Loc.GetString(success ? "lockpick-success" : "lockpick-fail", ("target", target)),
            target, args.User, success ? PopupType.Medium : PopupType.MediumCaution);
        _adminLog.Add(LogType.Action, success ? LogImpact.High : LogImpact.Medium,
            $"{ToPrettyString(args.User):user} {(success ? "picked" : "failed to pick")} the lock of {ToPrettyString(target):target} with {ToPrettyString(ent.Owner):tool}");

        if (success && !ent.Comp.SingleUse)
            return;

        _audio.PlayPvs(ent.Comp.BreakSound, target);
        QueueDel(ent);
    }

    private void OnExamined(Entity<LockpickableComponent> ent, ref ExaminedEvent args)
    {
        if (ent.Comp.HasTraces && args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("lockpick-traces"));
    }
}
