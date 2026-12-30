using Content.Goobstation.Common.Effects;
using Content.Goobstation.Common.BlockTeleport;
using Content.Server.Power.Components;
using Content.Shared._Pirate.QuantumTelepad;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events;
using Content.Shared.Examine;
using Content.Shared.Interaction;
using Content.Shared.Popups;
using Content.Shared.Power;
using Content.Shared.Whitelist;
using Content.Shared.Movement.Pulling.Systems;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Timing;
using System.Diagnostics.CodeAnalysis;

namespace Content.Server._Pirate.QuantumTelepad;

public sealed partial class QuantumTelepadSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly EntityWhitelistSystem _whitelist = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly PullingSystem _pullingSystem = default!;
    [Dependency] private readonly SparksSystem _sparks = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<QuantumTelepadComponent, ActivateInWorldEvent>(OnActivateInWorld);
        SubscribeLocalEvent<QuantumTelepadComponent, PowerChangedEvent>(OnPowerChanged);
        SubscribeLocalEvent<QuantumTelepadComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<QuantumTelepadComponent, PortDisconnectedEvent>(OnDisconnected);
    }

    private void OnActivateInWorld(Entity<QuantumTelepadComponent> entity, ref ActivateInWorldEvent args)
    {
        if (args.Handled)
            return;

        args.Handled = true;
        StartTeleport(entity);
    }

    private bool TryGetFirstQuantumConnection(EntityUid entity, [NotNullWhen(true)] out Entity<QuantumTelepadComponent>? connectedEntUid)
    {
        connectedEntUid = null;

        if (!TryComp<DeviceLinkSourceComponent>(entity, out var deviceLinkSink))
            return false;

        foreach (var linkedPort in deviceLinkSink.LinkedPorts)
            foreach (var port in linkedPort.Value)
                if (linkedPort.Key != entity && port.Source == "QuantumTelepad" && port.Sink == "QuantumTelepad")
                {
                    if (!TryComp<QuantumTelepadComponent>(linkedPort.Key, out var linkedTeleComp))
                        continue;

                    connectedEntUid = (linkedPort.Key, linkedTeleComp);
                    return true;
                }

        return false;
    }

    private void StartTeleport(Entity<QuantumTelepadComponent> entity)
    {
        if (entity.Comp.State is QuantumTelepadState.Teleporting || entity.Comp.State is QuantumTelepadState.ReceiveTeleporting)
            return;

        if (!TryGetFirstQuantumConnection(entity, out var connectedTelepad))
        {
            _popup.PopupEntity(Loc.GetString("quantum-telepad-not-found"), entity);
            return;
        }

        if (!CheckSenderTelepad(entity, connectedTelepad.Value))
            return;

        if (connectedTelepad.Value.Comp.State != QuantumTelepadState.Idle || !CheckReceiverTelepad(connectedTelepad.Value))
        {
            _popup.PopupEntity(Loc.GetString("quantum-telepad-receiver-error"), entity);
            return;
        }

        _audio.PlayPvs(entity.Comp.PreTeleportSound, entity);

        entity.Comp.TeleportAt = _timing.CurTime + TimeSpan.FromSeconds(2);
        entity.Comp.Partner = connectedTelepad.Value.Owner;
        connectedTelepad.Value.Comp.Partner = entity.Owner;

        SetState(entity, QuantumTelepadState.Teleporting);
        SetState(connectedTelepad.Value, QuantumTelepadState.ReceiveTeleporting);
    }

    private void SetState(Entity<QuantumTelepadComponent> entity, QuantumTelepadState state)
    {
        entity.Comp.State = state;
        if (!TryComp<AppearanceComponent>(entity, out var appearance))
            return;

        _appearance.SetData(entity, QuantumTelepadVisuals.State, state, appearance);
    }

    private void TeleportEntities(Entity<QuantumTelepadComponent> entity, Entity<QuantumTelepadComponent> teleportTo)
    {
        var lookupEntities = _lookup.GetEntitiesInRange(entity, entity.Comp.WorkingRange, flags: entity.Comp.LookupFlag);

        if (lookupEntities.Count == 0)
            return;

        var sent = 0;

        foreach (var lookupEntity in lookupEntities)
        {
            if (sent >= entity.Comp.MaxEntitiesToTeleportAtOnce)
                break;

            if (Transform(lookupEntity).Anchored || _whitelist.IsWhitelistPass(entity.Comp.Blacklist, lookupEntity))
                continue;
            if (_whitelist.IsWhitelistFail(entity.Comp.Whitelist, lookupEntity))
                continue;

            // Respect the same movement restrictions as portals before breaking pulls.
            var attempt = new TeleportAttemptEvent(false);
            RaiseLocalEvent(lookupEntity, ref attempt);
            if (attempt.Cancelled)
                continue;

            _pullingSystem.StopAllPulls(lookupEntity);

            _xform.SetWorldPosition(lookupEntity, _xform.GetWorldPosition(teleportTo));

            sent++;
        }

        if (sent == 0) // checking for any teleported ents
            return;

        _sparks.DoSparks(Transform(teleportTo).Coordinates, playSound: false);

        _audio.PlayPvs(entity.Comp.TeleportSound, entity);
        _audio.PlayPvs(entity.Comp.TeleportSound, teleportTo);
    }

    private bool CheckSenderTelepad(Entity<QuantumTelepadComponent> entity, Entity<QuantumTelepadComponent> connectedTelepad)
    {
        if (entity.Comp.MustBeAnchored && !Transform(entity).Anchored)
            return false;

        if (_timing.CurTime < entity.Comp.NextTeleport)
        {
            _popup.PopupEntity(Loc.GetString("quantum-telepad-recharging"), entity);
            return false;
        }

        if (TryComp<ApcPowerReceiverComponent>(entity, out var apcPower) && (!apcPower.Powered || apcPower.PowerDisabled))
        {
            _popup.PopupEntity(Loc.GetString("quantum-telepad-not-powered"), entity);
            return false;
        }

        if (entity.Comp.CheckConnectionRange && TryComp<DeviceLinkSourceComponent>(entity, out var deviceLinkSink) && !_xform.InRange(Transform(entity).Coordinates, Transform(connectedTelepad).Coordinates, deviceLinkSink.Range))
        {
            _popup.PopupEntity(Loc.GetString("quantum-telepad-out-of-range"), entity);
            return false;
        }

        return true;
    }

    private bool CheckReceiverTelepad(Entity<QuantumTelepadComponent> entity)
    {
        if (entity.Comp.MustBeAnchored && !Transform(entity).Anchored)
            return false;

        if (TryComp<ApcPowerReceiverComponent>(entity, out var apcPower) && (!apcPower.Powered || apcPower.PowerDisabled))
            return false;

        return true;
    }

    private void OnDisconnected(Entity<QuantumTelepadComponent> entity, ref PortDisconnectedEvent args)
    {
        if (entity.Comp.State != QuantumTelepadState.Teleporting || entity.Comp.Partner != args.RemovedPortUid || args.Port != "QuantumTelepad")
            return;

        ReleasePartner(entity);
        SetState(entity, QuantumTelepadState.Idle);
    }

    private void OnPowerChanged(Entity<QuantumTelepadComponent> entity, ref PowerChangedEvent args)
    {
        if (!args.Powered)
            ReleasePartner(entity);

        if (!args.Powered || entity.Comp.State == QuantumTelepadState.Unlit)
            SetState(entity, args.Powered ? QuantumTelepadState.Idle : QuantumTelepadState.Unlit);
    }

    private void ReleasePartner(Entity<QuantumTelepadComponent> entity)
    {
        var paired = entity.Comp.Partner;
        entity.Comp.Partner = null;
        if (paired is not { } uid || !TryComp<QuantumTelepadComponent>(uid, out var other) || other.Partner != entity.Owner)
            return;

        other.Partner = null;
        SetState((uid, other), QuantumTelepadState.Idle);
    }

    private void OnExamined(Entity<QuantumTelepadComponent> entity, ref ExaminedEvent args)
    {
        if (_timing.CurTime < entity.Comp.NextTeleport)
        {
            args.PushMarkup(Loc.GetString("quantum-telepad-examine-time-remaining",
                ("second", (int)((entity.Comp.NextTeleport - _timing.CurTime).TotalSeconds + 0.5f))));
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<QuantumTelepadComponent>();

        while (query.MoveNext(out var uid, out var comp))
        {
            if (comp.State is QuantumTelepadState.ReceiveTeleporting &&
                (!TryComp<QuantumTelepadComponent>(comp.Partner, out var sender) || sender.Partner != uid))
            {
                comp.Partner = null;
                SetState((uid, comp), QuantumTelepadState.Idle);
            }

            if (comp.State != QuantumTelepadState.Teleporting || _timing.CurTime < comp.TeleportAt)
                continue;

            var partner = comp.Partner;
            ReleasePartner((uid, comp));
            SetState((uid, comp), QuantumTelepadState.Idle);

            if (!TryGetFirstQuantumConnection(uid, out var connectedEnt) || connectedEnt.Value.Owner != partner)
            {
                _popup.PopupEntity(Loc.GetString("quantum-telepad-not-found"), uid);
                continue;
            }

            if (!CheckSenderTelepad((uid, comp), connectedEnt.Value))
                continue;

            if (!CheckReceiverTelepad(connectedEnt.Value))
            {
                _popup.PopupEntity(Loc.GetString("quantum-telepad-receiver-error"), uid);
                continue;
            }

            comp.NextTeleport = _timing.CurTime + TimeSpan.FromSeconds(comp.Delay);
            TeleportEntities((uid, comp), connectedEnt.Value);
        }
    }
}
