// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Pirate.Away;
using Content.Shared.ActionBlocker;
using Content.Shared.Administration;
using Content.Shared.Bed.Sleep;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Events;
using Content.Shared.SSDIndicator;
using Content.Shared.Verbs;
using Robust.Shared.Console;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Away;

[AnyCommand]
public sealed class AwayCommand : LocalizedEntityCommands
{
    public override string Command => "ssd";

    public override void Execute(IConsoleShell shell, string argStr, string[] args)
    {
        var minutes = 5;
        if (shell.Player?.AttachedEntity is not { } uid || args.Length > 1 ||
            args.Length == 1 && !int.TryParse(args[0], out minutes) ||
            !EntityManager.System<AwaySystem>().TryStart(uid, minutes))
            shell.WriteError(Help);
    }
}

public sealed class AwaySystem : EntitySystem
{
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly MobStateSystem _mob = default!;
    [Dependency] private readonly SleepingSystem _sleep = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly int[] Durations = [2, 5, 10];

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SSDIndicatorComponent, GetVerbsEvent<Verb>>(OnVerbs);
        SubscribeLocalEvent<SSDIndicatorComponent, GoAwayDoAfterEvent>(OnFinished);
        SubscribeLocalEvent<AwayComponent, MoveInputEvent>(OnInput);
        SubscribeLocalEvent<AwayComponent, SleepStateChangedEvent>(OnSleep);
        SubscribeLocalEvent<AwayComponent, MobStateChangedEvent>(OnState);
        SubscribeLocalEvent<AwayComponent, PlayerDetachedEvent>(OnDetached);
        SubscribeLocalEvent<AwayComponent, ExaminedEvent>(OnExamined);
    }

    private void OnVerbs(Entity<SSDIndicatorComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner || !args.CanInteract || !CanStart(ent.Owner))
            return;

        var category = new VerbCategory("pirate-away-category", null);
        foreach (var minutes in Durations)
        {
            args.Verbs.Add(new Verb
            {
                Category = category,
                Text = Loc.GetString("pirate-away-duration", ("minutes", minutes)),
                Act = () => TryStart(ent.Owner, minutes),
            });
        }
    }

    private bool CanStart(EntityUid uid)
    {
        return TryComp<SSDIndicatorComponent>(uid, out var indicator) && !indicator.IsSSD &&
               HasComp<ActorComponent>(uid) && !HasComp<AdminFrozenComponent>(uid) && _mob.IsAlive(uid) &&
               !HasComp<AwayComponent>(uid) && !HasComp<SleepingComponent>(uid) && _blocker.CanInteract(uid, null);
    }

    public bool TryStart(EntityUid uid, int minutes)
    {
        if (Array.IndexOf(Durations, minutes) < 0 || !CanStart(uid))
            return false;

        var ev = new GoAwayDoAfterEvent { Minutes = minutes, Player = Comp<ActorComponent>(uid).PlayerSession.UserId };
        return _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, uid, TimeSpan.FromSeconds(10), ev, uid)
        {
            BreakOnMove = true,
            BreakOnDamage = true,
            CancelDuplicate = false,
        });
    }

    private void OnFinished(Entity<SSDIndicatorComponent> ent, ref GoAwayDoAfterEvent args)
    {
        if (args.Handled || args.Cancelled || args.User != ent.Owner || !CanStart(ent.Owner) ||
            args.Player != Comp<ActorComponent>(ent.Owner).PlayerSession.UserId || !_sleep.TrySleeping(ent.Owner))
            return;

        args.Handled = true;
        EnsureComp<AwayComponent>(ent.Owner).Until = _timing.CurTime + TimeSpan.FromMinutes(args.Minutes);
    }

    private void OnInput(Entity<AwayComponent> ent, ref MoveInputEvent args)
    {
        if (args.HasDirectionalMovement)
            Finish(ent.Owner);
    }

    private void OnSleep(Entity<AwayComponent> ent, ref SleepStateChangedEvent args)
    {
        if (!args.FellAsleep)
            RemCompDeferred<AwayComponent>(ent.Owner);
    }

    private void OnState(Entity<AwayComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState != MobState.Alive)
            RemCompDeferred<AwayComponent>(ent.Owner);
    }

    private void OnDetached(EntityUid uid, AwayComponent component, PlayerDetachedEvent args) => Finish(uid);

    private void Finish(EntityUid uid)
    {
        RemCompDeferred<AwayComponent>(uid);
        _sleep.TryWaking(uid); // Never override chemically or otherwise forced sleep.
    }

    private void OnExamined(Entity<AwayComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
        {
            var minutes = Math.Max(1, (int) Math.Ceiling((ent.Comp.Until - _timing.CurTime).TotalMinutes));
            args.PushMarkup(Loc.GetString("pirate-away-examine", ("minutes", minutes)));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<AwayComponent>();
        while (query.MoveNext(out var uid, out var away))
        {
            if (_timing.CurTime >= away.Until)
                Finish(uid);
        }
    }
}
