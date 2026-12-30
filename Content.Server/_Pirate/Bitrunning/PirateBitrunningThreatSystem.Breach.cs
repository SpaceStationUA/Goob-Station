// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Chat.Systems;
using Content.Server.Power.EntitySystems;
using Content.Shared._Pirate.Bitrunning;
using Content.Shared.DoAfter;
using Content.Shared.Emag.Systems;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Movement.Systems;
using Content.Shared.Power;
using Robust.Shared.Player;

namespace Content.Server._Pirate.Bitrunning;

public sealed partial class PirateBitrunningThreatSystem
{
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;
    [Dependency] private readonly MobThresholdSystem _thresholds = default!;
    [Dependency] private readonly PirateBitrunningLinkSystem _links = default!;

    private TimeSpan _nextWarning;

    private void InitializeBreach()
    {
        SubscribeLocalEvent<PirateQuantumServerComponent, GotEmaggedEvent>(OnEmag);
        SubscribeLocalEvent<PirateBitrunningThreatActorComponent, PirateBitrunningThreatBreachEvent>(OnBreach);
        SubscribeLocalEvent<PirateByteforgeComponent, PowerChangedEvent>(OnForgePower);
        SubscribeLocalEvent<PirateByteforgeComponent, ComponentShutdown>(OnForgeLost);
        SubscribeLocalEvent<PirateBitrunningThreatEscapeComponent, RefreshMovementSpeedModifiersEvent>(OnSpeed);
        SubscribeLocalEvent<PirateBitrunningThreatEscapeComponent, MobStateChangedEvent>(OnEscapeDeath);
    }

    private void OnEmag(Entity<PirateQuantumServerComponent> ent, ref GotEmaggedEvent args)
    {
        if (args.Handled || !_emag.CompareFlag(args.Type, EmagType.Interaction) ||
            _emag.CheckFlag(ent.Owner, EmagType.Interaction))
            return;

        args.Handled = true;
        Notify(args.UserUid, "pirate-bitrunner-threat-emag");
        if (_server != ent.Owner)
            return;

        foreach (var uid in _actors)
        {
            if (TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor) && actor.Glitch)
                Notify(uid, "pirate-bitrunner-threat-jailbreak");
        }
    }

    private bool Jailbroken()
        => _server is { } server && Available(server) && HasComp<PirateQuantumServerComponent>(server) &&
           _emag.CheckFlag(server, EmagType.Interaction) && OnStation(server);

    private bool OnStation(EntityUid uid)
        => Available(_console) && Available(uid) && Transform(_console).GridUid is { } station &&
           Transform(uid).GridUid == station && this.IsPowered(uid, EntityManager);

    private bool OnGoal(EntityUid uid, EntityUid goal)
        => InDomain(goal) && HasComp<PirateBitrunningDeliveryPointComponent>(goal) &&
           Transform(uid).ParentUid == _grid &&
           _transform.GetGridOrMapTilePosition(uid) == _transform.GetGridOrMapTilePosition(goal);

    private bool CanBreach(EntityUid uid, PirateBitrunningThreatActorComponent actor)
        => actor.Glitch && InDomain(uid) && Controlled(uid, actor) && HasComp<ActorComponent>(uid) &&
           _mobState.IsAlive(uid) && actor.Goal is { } goal && OnGoal(uid, goal) &&
           actor.Forge is { } forge && HasComp<PirateByteforgeComponent>(forge) && OnStation(forge) &&
           Jailbroken() && _server is { } server && _links.InRange(server, forge) && Active();

    private void UpdateBreach(EntityUid uid, PirateBitrunningThreatActorComponent actor)
    {
        if (actor.Goal is { } goal)
        {
            if (actor.Breach != null && !CanBreach(uid, actor))
                _doAfter.Cancel(actor.Breach);

            // A cancelled attempt requires stepping off the pad and back on.
            if (!OnGoal(uid, goal))
                actor.Goal = null;

            return;
        }

        if (_server is not { } server || !Jailbroken() || !HasComp<ActorComponent>(uid) || !_mobState.IsAlive(uid))
            return;

        var pads = EntityQueryEnumerator<PirateBitrunningDeliveryPointComponent>();
        while (pads.MoveNext(out var pad, out _))
        {
            if (!OnGoal(uid, pad))
                continue;

            if (_links.FindForge(server, out _) is not { } forge)
                return;

            actor.Goal = pad;
            actor.Forge = forge;
            if (CanBreach(uid, actor))
                StartBreach(uid, actor, forge);

            return;
        }
    }

    private void StartBreach(EntityUid uid, PirateBitrunningThreatActorComponent actor, EntityUid forge)
    {
        var mechanical = actor.Role == PirateBitrunningThreatRole.Netguardian;
        var seconds = mechanical ? 10 : 2;
        var runners = EntityQueryEnumerator<PirateBitrunningSessionComponent>();
        while (runners.MoveNext(out _, out var session))
        {
            if (session.Console != _console || session.Ending || !InDomain(session.Avatar) ||
                !HasComp<ActorComponent>(session.Avatar) || !_mobState.IsAlive(session.Avatar))
                continue;

            // After four runners this already exceeds a typical run. Bound the product for upgraded servers.
            seconds = Math.Min(6250, seconds * 5);
            Notify(session.Avatar, "pirate-bitrunner-threat-warning");
        }

        var attempt = new DoAfterArgs(EntityManager, uid, TimeSpan.FromSeconds(seconds + 1),
            new PirateBitrunningThreatBreachEvent(), uid)
        {
            BreakOnDamage = true,
            BreakOnMove = true,
            BlockDuplicate = true,
            NeedHand = false,
        };

        if (!_doAfter.TryStartDoAfter(attempt, out actor.Breach))
            return;

        Notify(uid, "pirate-bitrunner-threat-scanning");
        if (_timing.CurTime < _nextWarning)
            return;

        _nextWarning = _timing.CurTime + TimeSpan.FromSeconds(30);
        _chat.DispatchStationAnnouncement(forge, Loc.GetString(mechanical
            ? "pirate-bitrunner-threat-mechanical"
            : "pirate-bitrunner-threat-breach"), playDefaultSound: false);
    }

    private void OnBreach(Entity<PirateBitrunningThreatActorComponent> ent, ref PirateBitrunningThreatBreachEvent args)
    {
        var actor = ent.Comp;
        if (args.Handled || actor.Breach != args.DoAfter.Id || args.User != ent.Owner)
            return;

        args.Handled = true;
        actor.Breach = null;
        if (args.Cancelled || !_actors.Contains(ent.Owner) || actor.Forge is not { } forge ||
            !CanBreach(ent.Owner, actor))
            return;

        // Rebuild from the role loadout. No inventory, implants, containers or pulled objects cross maps.
        var replacement = CreateMob(actor.Role, Transform(forge).Coordinates);
        var escape = EnsureComp<PirateBitrunningThreatEscapeComponent>(replacement);
        escape.Forge = forge;
        escape.Mechanical = actor.Role == PirateBitrunningThreatRole.Netguardian;
        if (!escape.Mechanical)
        {
            var health = Math.Clamp(100 + (int)Math.Ceiling((_meter?.Score ?? 0) * 0.2), 200, 500);
            _thresholds.SetMobStateThreshold(replacement, health + 100, MobState.Dead);
            _thresholds.SetMobStateThreshold(replacement, health, MobState.Critical);
            _thresholds.SetMobStateThreshold(replacement, health - 15, MobState.SoftCritical);
        }

        _actors.Remove(ent.Owner);
        RemComp<PirateBitrunningTemporaryMindComponent>(actor.TemporaryMind);
        _mind.TransferTo(actor.TemporaryMind, replacement);
        QueueDel(ent.Owner);
        Notify(replacement, "pirate-bitrunner-threat-escaped");
        if (escape.Mechanical)
            _chat.DispatchStationAnnouncement(forge, Loc.GetString("pirate-bitrunner-threat-deployed"));
    }

    private void OnForgePower(Entity<PirateByteforgeComponent> ent, ref PowerChangedEvent args)
        => SetForgePower(ent.Owner, args.Powered);

    private void OnForgeLost(Entity<PirateByteforgeComponent> ent, ref ComponentShutdown args)
    {
        _links.InvalidateForges();
        SetForgePower(ent.Owner, false);
    }

    private void SetForgePower(EntityUid forge, bool powered)
    {
        if (!powered)
        {
            foreach (var uid in _actors)
            {
                if (TryComp<PirateBitrunningThreatActorComponent>(uid, out var actor) &&
                    actor.Forge == forge && actor.Breach != null)
                    _doAfter.Cancel(actor.Breach);
            }
        }

        var escaped = EntityQueryEnumerator<PirateBitrunningThreatEscapeComponent>();
        while (escaped.MoveNext(out var uid, out var actor))
        {
            if (actor.Forge != forge || actor.Mechanical || actor.Slowed == !powered)
                continue;

            actor.Slowed = !powered;
            _speed.RefreshMovementSpeedModifiers(uid);
            if (!powered)
                Notify(uid, "pirate-bitrunner-threat-forge-lost");
        }
    }

    private void OnSpeed(Entity<PirateBitrunningThreatEscapeComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        if (ent.Comp.Slowed)
            args.ModifySpeed(0.5f);
    }

    private void OnEscapeDeath(Entity<PirateBitrunningThreatEscapeComponent> ent, ref MobStateChangedEvent args)
    {
        if (args.NewMobState == MobState.Dead)
            QueueDel(ent.Owner);
    }
}
