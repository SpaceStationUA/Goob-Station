// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Shared.GPS;
using Content.Goobstation.Shared.GPS.Components;
using Content.Server.Popups;
using Content.Shared._Pirate.GPS;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Trigger;
using Content.Shared.Trigger.Components.Effects;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Pirate.Server.GPS;

[RegisterComponent]
public sealed partial class GpsPartnerCooldownComponent : Component
{
    public TimeSpan NextManual;
    public TimeSpan NextAutomatic;
}

/// <summary>Impstation SOS adapted for two mutually tracked GPS devices without radio coverage.</summary>
public sealed class GpsPartnerSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly MobStateSystem _mobs = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly AudioSystem _audio = default!;

    private static readonly TimeSpan Cooldown = TimeSpan.FromSeconds(30);
    private static readonly SoundSpecifier Beep = new SoundPathSpecifier("/Audio/Machines/Nuke/general_beep.ogg");

    public override void Initialize()
    {
        base.Initialize();
        Subs.BuiEvents<GPSComponent>(GpsUiKey.Key, subs => subs.Event<GpsPartnerSosMessage>(OnManual));
        SubscribeLocalEvent<RattleOnTriggerComponent, TriggerEvent>(OnRattle);
    }

    private void OnManual(Entity<GPSComponent> gps, ref GpsPartnerSosMessage args)
    {
        if (!_hands.IsHolding(args.Actor, gps.Owner) || !_mobs.IsAlive(args.Actor))
            return;

        var sent = TrySend(gps, args.Actor, false);
        _popup.PopupEntity(Loc.GetString(sent ? "gps-partner-sent" : "gps-partner-unavailable"), args.Actor, args.Actor);
    }

    private void OnRattle(Entity<RattleOnTriggerComponent> implant, ref TriggerEvent args)
    {
        if (!implant.Comp.RelayToStationWhenOffStation || !implant.Comp.TargetUser
            || args.User is not { } patient || (args.Key != null && !implant.Comp.KeysIn.Contains(args.Key))
            || (!_mobs.IsCritical(patient) && !_mobs.IsDead(patient)))
            return;

        var devices = EntityQueryEnumerator<GPSComponent>();
        while (devices.MoveNext(out var uid, out var gps))
        {
            if (gps.Enabled && gps.TrackedEntity != null && GetCarrier(uid) == patient)
                TrySend((uid, gps), patient, true);
        }
    }

    public bool TrySend(Entity<GPSComponent> source, EntityUid user, bool automatic)
    {
        if (!source.Comp.Enabled || source.Comp.TrackedEntity is not { } tracked
            || !TryGetEntity(tracked, out var other) || other == source.Owner
            || !TryComp<GPSComponent>(other, out var receiver) || !receiver.Enabled
            || receiver.TrackedEntity != GetNetEntity(source.Owner))
            return false;

        var map = Transform(source.Owner).MapID;
        if (map == MapId.Nullspace || Transform(other.Value).MapID != map
            || GetCarrier(source.Owner) != user || GetCarrier(other.Value) is not { } partner || partner == user)
            return false;

        // A manual request must not suppress an implant alert moments later.
        var cooldown = EnsureComp<GpsPartnerCooldownComponent>(source.Owner);
        ref var next = ref (automatic ? ref cooldown.NextAutomatic : ref cooldown.NextManual);
        if (next > _timing.CurTime)
            return false;
        next = _timing.CurTime + Cooldown;

        var tile = _transform.GetGridOrMapTilePosition(source.Owner);
        var key = automatic ? "gps-partner-alert" : "gps-partner-help";
        _popup.PopupEntity(Loc.GetString(key, ("x", tile.X), ("y", tile.Y)), partner, partner, PopupType.LargeCaution);
        _audio.PlayEntity(Beep, partner, partner);
        return true;
    }

    private EntityUid? GetCarrier(EntityUid device)
    {
        while (_containers.TryGetContainingContainer(device, out var container))
        {
            device = container.Owner;
            if (HasComp<MobStateComponent>(device))
                return device;
        }

        return null;
    }
}
