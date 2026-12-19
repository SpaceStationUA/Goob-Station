// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Server.Cargo.Components;
using Content.Server.Chat.Systems;
using Content.Shared._Pirate.Objectives;
using Content.Shared.DoAfter;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Mind;
using Content.Shared.Verbs;
using Robust.Shared.Map.Components;

namespace Content.Server._Pirate.Objectives.Operations;

// Trade station objective inspired by Trauma and Starlight. Pirate rewards the contract only.
[RegisterComponent]
public sealed partial class TradeTakeoverBeaconComponent : Component
{
    public TimeSpan? End;
    public TimeSpan Remaining = TimeSpan.FromMinutes(6);
    public TimeSpan ReadyAt;
    public TimeSpan DisarmTime = TimeSpan.FromSeconds(5);
}

public sealed partial class FieldOperationSystem
{
    [Dependency] private readonly SharedMindSystem _minds = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedDoAfterSystem _doAfter = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ChatSystem _chat = default!;

    private void InitializeTrade()
    {
        SubscribeLocalEvent<TradeTakeoverBeaconComponent, GetVerbsEvent<ActivationVerb>>(OnVerbs);
        SubscribeLocalEvent<TradeTakeoverBeaconComponent, ExaminedEvent>(OnExamine);
        SubscribeLocalEvent<TradeTakeoverBeaconComponent, TradeBeaconDoAfterEvent>(OnDisarm);
    }

    private bool OnPallet(TransformComponent xf, EntityUid? station)
    {
        if (xf.GridUid is not { } grid || xf.ParentUid != grid || !IsTradeGrid(grid, station) ||
            !TryComp<MapGridComponent>(grid, out var map))
            return false;

        foreach (var uid in _maps.GetAnchoredEntities(grid, map, xf.Coordinates))
        {
            if (TryComp<CargoPalletComponent>(uid, out var pad) && pad.PalletType != 0)
                return true;
        }
        return false;
    }

    private void OnVerbs(Entity<TradeTakeoverBeaconComponent> ent, ref GetVerbsEvent<ActivationVerb> args)
    {
        if (!args.CanAccess || !args.CanInteract || args.Hands == null || ActiveJob(ent.Owner) == null)
            return;

        var user = args.User;
        var armed = ent.Comp.End != null;
        args.Verbs.Add(new ActivationVerb
        {
            Text = Loc.GetString(armed ? "pirate-contract-trade-disarm" : "pirate-contract-trade-activate"),
            Act = () => UseBeacon(ent, user, armed),
        });
    }

    private void UseBeacon(Entity<TradeTakeoverBeaconComponent> ent, EntityUid user, bool disarm)
    {
        if (ActiveJob(ent.Owner) is not { } job || disarm != (ent.Comp.End != null) ||
            !_interaction.InRangeAndAccessible(user, ent.Owner))
            return;

        if (disarm)
        {
            _doAfter.TryStartDoAfter(new DoAfterArgs(EntityManager, user, ent.Comp.DisarmTime,
                new TradeBeaconDoAfterEvent(), ent.Owner, ent.Owner)
            {
                BreakOnMove = true,
                BreakOnDamage = true,
                NeedHand = true,
                DuplicateCondition = DuplicateConditions.SameEvent,
            });
            return;
        }

        if (!_minds.TryGetMind(user, out var mindId, out var mind) || mind.OwnedEntity != user || job.Comp.Agent != mindId)
        {
            _popup.PopupEntity(Loc.GetString("pirate-contract-trade-owner"), ent.Owner, user);
            return;
        }

        if (_timing.CurTime < ent.Comp.ReadyAt)
        {
            _popup.PopupEntity(Loc.GetString("pirate-contract-trade-wait",
                ("seconds", Seconds(ent.Comp.ReadyAt - _timing.CurTime))), ent.Owner, user);
            return;
        }

        var xf = Transform(ent.Owner);
        if (!OnPallet(xf, job.Comp.Station) || !_transform.AnchorEntity(ent.Owner, xf))
        {
            _popup.PopupEntity(Loc.GetString("pirate-contract-trade-invalid"), ent.Owner, user);
            return;
        }

        ent.Comp.End = _timing.CurTime + ent.Comp.Remaining;
        Announce(job.Comp, Loc.GetString("pirate-contract-trade-start", ("seconds", Seconds(ent.Comp.Remaining))));
    }

    private void Announce(FieldOperationComponent job, string message)
    {
        if (job.Station is { } station && !TerminatingOrDeleted(station))
            _chat.DispatchStationAnnouncement(station, message, Loc.GetString("pirate-contract-trade-sender"),
                colorOverride: Color.Yellow);
    }

    private void OnDisarm(Entity<TradeTakeoverBeaconComponent> ent, ref TradeBeaconDoAfterEvent args)
    {
        if (args.Cancelled || args.Handled || ent.Comp.End is not { } end || end <= _timing.CurTime ||
            ActiveJob(ent.Owner) is not { } job || !_interaction.InRangeAndAccessible(args.User, ent.Owner))
            return;

        args.Handled = true;
        PauseBeacon(ent, job.Comp, end);
    }

    private void PauseBeacon(Entity<TradeTakeoverBeaconComponent> ent, FieldOperationComponent job, TimeSpan end)
    {
        ent.Comp.Remaining = TimeSpan.FromSeconds(Math.Max(1, (end - _timing.CurTime).TotalSeconds));
        ent.Comp.End = null;
        ent.Comp.ReadyAt = _timing.CurTime + TimeSpan.FromSeconds(20);
        _transform.Unanchor(ent.Owner);
        Announce(job, Loc.GetString("pirate-contract-trade-stop"));
    }

    private static int Seconds(TimeSpan time) => Math.Max(0, (int) Math.Ceiling(time.TotalSeconds));

    private void OnExamine(Entity<TradeTakeoverBeaconComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("pirate-contract-trade-time",
                ("seconds", Seconds(ent.Comp.End - _timing.CurTime ?? ent.Comp.Remaining))));
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<TradeTakeoverBeaconComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var beacon, out var xf))
        {
            if (beacon.End is not { } end)
                continue;
            if (ActiveJob(uid) is not { } job)
            {
                QueueDel(uid);
                continue;
            }

            if (!xf.Anchored || !OnPallet(xf, job.Comp.Station))
            {
                PauseBeacon((uid, beacon), job.Comp, end);
                continue;
            }

            if (_timing.CurTime < end)
                continue;

            beacon.End = null;
            _code.SetCompleted(job.Owner);
            Announce(job.Comp, Loc.GetString("pirate-contract-trade-finish"));
            QueueDel(uid);
        }
    }
}
