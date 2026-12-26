// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Administration.Logs;
using Content.Server.Popups;
using Content.Shared._Pirate.ArmWrestling;
using Content.Shared._Pirate.Input;
using Content.Shared._Pirate.Lockpicking;
using Content.Shared.Database;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Lock;
using Content.Shared.Popups;
using Robust.Server.Audio;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server._Pirate.Lockpicking;

/// <summary>
/// Lets players pick storage locks and temporarily open access-controlled doors.
/// </summary>
public sealed partial class LockpickSystem : SharedLockpickingSystem
{
    [Dependency] private readonly IAdminLogManager _adminLog = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly LockSystem _lock = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IRobustRandom _random = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<LockpickComponent, AfterInteractEvent>(OnAfterInteract);
        SubscribeLocalEvent<LockpickingComponent, LockpickDoAfterEvent>(OnDoAfter);
        SubscribeLocalEvent<LockpickingComponent, PlayerDetachedEvent>(OnDetached);
        SubscribeLocalEvent<LockpickTracesComponent, ExaminedEvent>(OnExamined);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<ActiveLockpickComponent, LockpickComponent>();
        while (query.MoveNext(out var uid, out var active, out var pick))
        {
            // The do-after raises no event if its user is gone.
            if (!_doAfter.IsRunning(active.DoAfter))
            {
                RemCompDeferred<ActiveLockpickComponent>(uid);
                continue;
            }

            if (active.Challenge.Door ? !IsClosedAirlock(active.Target) : !_lock.IsLocked(active.Target))
            {
                _doAfter.Cancel(active.DoAfter);
                continue;
            }

            if (Timing.CurTime < active.NextEffect)
                continue;

            active.NextEffect = Timing.CurTime + pick.EffectInterval;
            _audio.PlayPvs(pick.Sound, active.Target);
            if (pick.Effect is { } effect)
                Spawn(effect, Transform(active.Target).Coordinates);
        }
    }

    private void OnAfterInteract(Entity<LockpickComponent> ent, ref AfterInteractEvent args)
    {
        if (args.Handled || !args.CanReach || args.Target is not { } target ||
            EntityManager.IsQueuedForDeletion(ent) || HasComp<ArmWrestlerComponent>(args.User) ||
            GetChallenge(target, args.User, ent.Comp) is not { } challenge)
            return;

        args.Handled = true;

        if (challenge.Tier == LockpickTier.None || challenge.Tier > ent.Comp.Tier)
        {
            _popup.PopupEntity(Loc.GetString("lockpick-too-complex", ("target", target)), target, args.User);
            return;
        }

        // The previous user may have handed the lockpick over without their attempt having noticed it yet.
        if (TryComp<ActiveLockpickComponent>(ent, out var previous) && previous.DoAfter.Uid != args.User)
            _doAfter.Cancel(previous.DoAfter);

        // The timer is a deadline. Direct cancellation to the user even if the pick is deleted.
        var doAfter = new DoAfterArgs(EntityManager, args.User, challenge.TimeLimit, new LockpickDoAfterEvent(), args.User, target, ent)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            NeedHand = true,
            MultiplyDelay = false,
            DuplicateCondition = DuplicateConditions.SameEvent,
        };

        if (!_doAfter.TryStartDoAfter(doAfter, out var id) || !_doAfter.IsRunning(id))
            return;

        var active = EnsureComp<ActiveLockpickComponent>(ent);
        active.DoAfter = id.Value;
        active.Target = target;
        active.Challenge = challenge;
        active.NextEffect = Timing.CurTime;

        var game = AddComp<LockpickingComponent>(args.User);
        game.DoAfterIndex = id.Value.Index;
        game.Deadline = Timing.CurTime + challenge.TimeLimit;
        game.Rounds = challenge.Rounds;
        game.Sequence = ArrowSequence.Generate(_random.Next(), challenge.Length);
        Dirty(args.User, game);

        _popup.PopupEntity(Loc.GetString("lockpick-start"), target, args.User);
        _adminLog.Add(LogType.Action, LogImpact.Medium,
            $"{ToPrettyString(args.User):user} started picking the lock of {ToPrettyString(target):target} with {ToPrettyString(ent.Owner):tool}");
    }

    protected override void OnRowEnded(Entity<LockpickingComponent> ent)
    {
        var game = ent.Comp;
        if (!game.Solved && game.Fumbles < LockpickingComponent.Attempts)
        {
            game.Round++;
            game.Progress = 0;
            game.Sequence = ArrowSequence.Generate(_random.Next(), Math.Min(game.Sequence.Length + 1, 8));
            return;
        }

        // Finish on the next do-after update, including its final hand, movement and reach checks.
        if (TryComp<DoAfterComponent>(ent, out var actions)
            && _doAfter.TryGetDoAfter(actions, game.DoAfterIndex, out var action))
        {
            var elapsed = Timing.CurTime - action.StartTime;
            _doAfter.GetArgs(action).Delay = elapsed > TimeSpan.Zero ? elapsed : TimeSpan.FromTicks(1);
            Dirty(ent.Owner, actions);
        }
    }

    private void OnDetached(Entity<LockpickingComponent> ent, ref PlayerDetachedEvent args)
    {
        _doAfter.Cancel(ent.Owner, ent.Comp.DoAfterIndex);
    }

    private void OnDoAfter(Entity<LockpickingComponent> ent, ref LockpickDoAfterEvent args)
    {
        if (ent.Comp.DoAfterIndex != args.DoAfter.Index)
            return;

        var success = ent.Comp.Solved;
        var timedOut = !success && ent.Comp.Fumbles < LockpickingComponent.Attempts;
        RemComp<LockpickingComponent>(ent);

        // A handed-off pick may already be working on a different lock.
        if (args.Used is not { } tool || !TryComp<ActiveLockpickComponent>(tool, out var active)
            || active.DoAfter != args.DoAfter.Id)
            return;

        var challenge = active.Challenge;
        var target = active.Target;
        RemComp<ActiveLockpickComponent>(tool);
        if (args.Cancelled || args.Handled || args.Target != target ||
            EntityManager.IsQueuedForDeletion(tool) || !TryComp<LockpickComponent>(tool, out var pick) ||
            EntityManager.IsQueuedForDeletion(target) || GetChallenge(target, args.User, pick) != challenge ||
            challenge.Tier > pick.Tier)
            return;

        args.Handled = true;
        if (success)
        {
            if (challenge.Door)
            {
                // Bypass ID for this opening only. Bolts, power and other opening restrictions still apply.
                if (!_doors.TryOpen(target, quiet: true))
                    return;
            }
            else
                _lock.Unlock(target, null);
        }

        if (pick.LeavesTraces)
            EnsureComp<LockpickTracesComponent>(target);

        var message = success ? "lockpick-success" : timedOut ? "lockpick-timeout" : "lockpick-fail";
        _popup.PopupEntity(Loc.GetString(message), target, args.User, success ? PopupType.Medium : PopupType.MediumCaution);
        _adminLog.Add(LogType.Action, success ? LogImpact.High : LogImpact.Medium,
            $"{ToPrettyString(args.User):user} {(success ? "picked" : "failed to pick")} the lock of {ToPrettyString(target):target} with {ToPrettyString(tool):tool}");

        if (success)
            return;

        _audio.PlayPvs(pick.BreakSound, target);
        QueueDel(tool);
    }

    private void OnExamined(Entity<LockpickTracesComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("lockpick-traces"));
    }
}
