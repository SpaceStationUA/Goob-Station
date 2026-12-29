// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.ActionBlocker;
using Content.Shared.Examine;
using Content.Shared.Hands;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Popups;
using Robust.Shared.Containers;
using Robust.Shared.Player;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.RemotePlushies;

/// <summary>
/// The screenless Starlight remote only needs movement. Goob's RemoteControlSystem
/// visits the target with the player's mind, which would let a toy relay sight and sound.
/// </summary>
public sealed class RemotePlushieSystem : EntitySystem
{
    [Dependency] private readonly ActionBlockerSystem _blocker = default!;
    [Dependency] private readonly ItemToggleSystem _toggle = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly SharedInteractionSystem _interaction = default!;
    [Dependency] private readonly SharedMoverController _mover = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private TimeSpan _nextCheck;
    private int _nextChannel = 100000;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<RemotePlushieComponent, MapInitEvent>(OnMapInit);
        SubscribeLocalEvent<RemotePlushieComponent, InteractUsingEvent>(OnPair);
        SubscribeLocalEvent<RemotePlushieComponent, ExaminedEvent>(OnExamineToy);
        SubscribeLocalEvent<ToyRemoteComponent, ExaminedEvent>(OnExamineRemote);
        SubscribeLocalEvent<ToyRemoteComponent, ItemToggleActivateAttemptEvent>(OnActivateAttempt);
        SubscribeLocalEvent<ToyRemoteComponent, ItemToggledEvent>(OnToggled);
        SubscribeLocalEvent<ToyRemoteComponent, GotUnequippedHandEvent>(OnUnequipped);
        SubscribeLocalEvent<ToyRemoteComponent, ComponentShutdown>(OnShutdown);
    }

    private void OnMapInit(Entity<RemotePlushieComponent> ent, ref MapInitEvent args)
    {
        ent.Comp.Channel = _nextChannel++;
    }

    private void OnPair(Entity<RemotePlushieComponent> ent, ref InteractUsingEvent args)
    {
        if (args.Handled || !TryComp<ToyRemoteComponent>(args.Used, out var remote)
            || !_hands.IsHolding(args.User, args.Used))
            return;

        args.Handled = true;
        _toggle.TryDeactivate(args.Used);
        remote.Toy = ent.Owner;
        _popup.PopupEntity(Loc.GetString("toy-remote-paired", ("channel", ent.Comp.Channel.ToString())), args.User, args.User);
    }

    private void OnExamineToy(Entity<RemotePlushieComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange)
            args.PushMarkup(Loc.GetString("toy-remote-channel", ("channel", ent.Comp.Channel.ToString())));
    }

    private void OnExamineRemote(Entity<ToyRemoteComponent> ent, ref ExaminedEvent args)
    {
        if (args.IsInDetailsRange && TryComp<RemotePlushieComponent>(ent.Comp.Toy, out var toy))
            args.PushMarkup(Loc.GetString("toy-remote-channel", ("channel", toy.Channel.ToString())));
    }

    private void OnActivateAttempt(Entity<ToyRemoteComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (args.Cancelled)
            return;

        if (!HasComp<RemotePlushieComponent>(ent.Comp.Toy))
        {
            args.Cancelled = true;
            args.Popup = Loc.GetString("toy-remote-unpaired");
            return;
        }

        if (args.User is not { } user || !CanControl(ent, user)
            || HasComp<RelayInputMoverComponent>(user)
            || HasComp<MovementRelayTargetComponent>(ent.Comp.Toy))
        {
            args.Cancelled = true;
            args.Popup = Loc.GetString("toy-remote-unavailable");
        }
    }

    private bool CanControl(Entity<ToyRemoteComponent> ent, EntityUid user)
    {
        return ent.Comp.Toy is { } toy && HasComp<RemotePlushieComponent>(toy)
            && HasComp<InputMoverComponent>(user) && HasComp<ActorComponent>(user)
            && _hands.IsHolding(user, ent.Owner) && _blocker.CanConsciouslyPerformAction(user)
            && !_containers.IsEntityInContainer(toy) && !_containers.IsEntityInContainer(user)
            && _interaction.InRangeUnobstructed(user, toy, ent.Comp.Range);
    }

    private void OnToggled(Entity<ToyRemoteComponent> ent, ref ItemToggledEvent args)
    {
        if (args.Activated && args.User is { } user && ent.Comp.Toy is { } toy)
        {
            ent.Comp.Controller = user;
            _mover.SetRelay(user, toy);
        }
        else
            Stop(ent);
    }

    private void OnUnequipped(Entity<ToyRemoteComponent> ent, ref GotUnequippedHandEvent args)
    {
        _toggle.TryDeactivate(ent.Owner);
    }

    private void OnShutdown(Entity<ToyRemoteComponent> ent, ref ComponentShutdown args)
    {
        Stop(ent);
    }

    private void Stop(Entity<ToyRemoteComponent> ent)
    {
        if (ent.Comp.Controller is not { } user)
            return;

        ent.Comp.Controller = null;
        if (TryComp<RelayInputMoverComponent>(user, out var relay) && relay.RelayEntity == ent.Comp.Toy)
            RemComp<RelayInputMoverComponent>(user);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        if (_timing.CurTime < _nextCheck)
            return;

        _nextCheck = _timing.CurTime + TimeSpan.FromSeconds(0.25);
        var query = EntityQueryEnumerator<ToyRemoteComponent>();
        while (query.MoveNext(out var uid, out var remote))
        {
            if (remote.Controller is not { } user)
                continue;

            if (!TryComp<RelayInputMoverComponent>(user, out var relay) || relay.RelayEntity != remote.Toy
                || !CanControl((uid, remote), user))
                _toggle.TryDeactivate(uid);
        }
    }
}
