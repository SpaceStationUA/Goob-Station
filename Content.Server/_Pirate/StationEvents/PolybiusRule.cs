// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Server.Arcade.BlockGame;
using Content.Server.Arcade.SpaceVillain;
using Content.Server.Cargo.Components;
using Content.Server.Cargo.Systems;
using Content.Server.Radio.EntitySystems;
using Content.Server.StationEvents.Events;
using Content.Shared.Cargo.Components;
using Content.Shared.Doors.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Maps;
using Content.Shared.Mobs.Components;
using Content.Shared.Physics;
using Content.Shared.Popups;
using Content.Shared.Station.Components;
using Content.Shared.VendingMachines;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;

namespace Content.Server._Pirate.StationEvents;

public sealed class PolybiusRule : StationEventSystem<PolybiusRuleComponent>
{
    [Dependency] private readonly CargoSystem _cargo = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly RadioSystem _radio = default!;
    [Dependency] private readonly TurfSystem _turf = default!;

    private static readonly Direction[] VendingMachineSides =
        [Direction.North, Direction.East, Direction.South, Direction.West];

    protected override void Started(EntityUid uid, PolybiusRuleComponent comp, GameRuleComponent gameRule,
        GameRuleStartedEvent args)
    {
        base.Started(uid, comp, gameRule, args);

        if (!TryGetRandomStation(out var station))
            return;

        var deliverFirst = RobustRandom.Prob(comp.DeliveryChance);
        if (deliverFirst && TryDeliver(station.Value, comp))
            return;

        if (!TryPlaceArcade(station.Value, comp.Prototype) && !deliverFirst)
            TryDeliver(station.Value, comp);
    }

    private bool TryDeliver(EntityUid station, PolybiusRuleComponent comp)
    {
        if (!TryComp<StationCargoOrderDatabaseComponent>(station, out var orders)
            || !TryComp<StationDataComponent>(station, out var stationData))
            return false;

        var product = Loc.GetString(comp.Product);
        var approver = Loc.GetString(comp.Approver);
        var requester = Loc.GetString(comp.Requester);
        var reason = Loc.GetString(comp.Reason);

        // Pirate telepads need an explicit destination. Use the existing cargo gift route.
        if (!orders.Orders.ContainsKey(comp.Account)
            || _cargo.GetOutstandingOrderCount((station, orders), comp.Account) >= orders.Capacity)
            return false;

        var delivered = _cargo.AddAndApproveOrder(station,
            comp.Prototype,
            product,
            0,
            1,
            requester,
            reason,
            approver,
            orders,
            comp.Account,
            (station, stationData));

        // Dispatch spawns the gift but leaves its entry in the console's approval queue.
        _cargo.RemoveOrder(station, comp.Account, orders.NumOrdersCreated, orders);
        if (!delivered)
            return false;

        AnnounceApproval(station, comp, product, approver);
        return true;
    }

    private void AnnounceApproval(EntityUid station, PolybiusRuleComponent comp, string product, string approver)
    {
        var popup = Loc.GetString(comp.Popup, ("approver", approver));
        EntityUid? radioSource = null;

        using var consoles = EntityQueryEnumerator<CargoOrderConsoleComponent, TransformComponent>();
        while (consoles.MoveNext(out var console, out var consoleComp, out var xform))
        {
            if (consoleComp.Account != comp.Account
                || !xform.Anchored
                || StationSystem.GetOwningStation(console, xform) != station)
                continue;

            Audio.PlayPvs(comp.ApprovalSound, console);
            _popup.PopupEntity(popup, console, PopupType.Medium);
            radioSource ??= console;
        }

        if (radioSource is not { } source)
            return;

        var message = Loc.GetString("cargo-console-unlock-approved-order-broadcast",
            ("productName", product),
            ("orderAmount", 1),
            ("approver", approver),
            ("cost", Loc.GetString(comp.Cost)));
        _radio.SendRadioMessage(source, message, PrototypeManager.Index(comp.Account).RadioChannel, source,
            escapeMarkup: false);
    }

    // Pirate leaves working cabinets intact and keeps the path in front of the new cabinet clear.
    private bool TryPlaceArcade(EntityUid station, EntProtoId prototype)
    {
        var spots = new List<(EntityCoordinates Coordinates, Angle Rotation)>();
        AddSpots<BlockGameArcadeComponent>(station, spots);
        AddSpots<SpaceVillainArcadeComponent>(station, spots);
        if (spots.Count == 0)
            AddSpots<VendingMachineComponent>(station, spots);

        if (spots.Count == 0)
            return false;

        var (spot, rotation) = RobustRandom.Pick(spots);
        SpawnAttachedTo(prototype, spot, rotation: rotation);
        return true;
    }

    private void AddSpots<T>(EntityUid station, List<(EntityCoordinates, Angle)> spots) where T : IComponent
    {
        var query = EntityQueryEnumerator<T, TransformComponent>();
        while (query.MoveNext(out var machine, out _, out var xform))
        {
            if (!xform.Anchored || StationSystem.GetOwningStation(machine, xform) != station)
                continue;

            var front = xform.LocalRotation.GetCardinalDir();
            foreach (var side in VendingMachineSides)
            {
                if (side == front || side == front.GetOpposite())
                    continue;

                var coordinates = xform.Coordinates.Offset(side.ToVec());
                if (IsClear(coordinates)
                    && IsClear(coordinates.Offset(front.ToVec()))
                    && IsClear(coordinates.Offset(side.ToVec())))
                    spots.Add((coordinates, xform.LocalRotation));
            }
        }
    }

    private bool IsClear(EntityCoordinates coords)
    {
        return _turf.TryGetTileRef(coords, out var tile)
               && !_turf.IsSpace(tile.Value)
               && !_turf.GetContentTileDefinition(tile.Value).IsSubFloor
               && !_turf.IsTileBlocked(tile.Value, CollisionGroup.MobMask)
               && !_turf.GetEntitiesInTile(coords, LookupFlags.Uncontained).Any(e =>
                   HasComp<DoorComponent>(e) || HasComp<MobStateComponent>(e));
    }
}
