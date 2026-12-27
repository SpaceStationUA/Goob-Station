// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Diagnostics.CodeAnalysis;
using System.Linq;
using Content.Server.Cargo.Components;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Components;
using Content.Shared.DeviceLinking;
using Content.Shared.DeviceLinking.Events; // Pirate
using Content.Shared.Power;
using Content.Shared.Station.Components;
using Robust.Shared.Audio;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server.Cargo.Systems;

public sealed partial class CargoSystem
{
    private void InitializeTelepad()
    {
        SubscribeLocalEvent<CargoOrderConsoleComponent, NewLinkEvent>(OnReceiverLinked); // Pirate
        SubscribeLocalEvent<CargoOrderConsoleComponent, PortDisconnectedEvent>(OnReceiverDisconnected); // Pirate
        SubscribeLocalEvent<CargoTelepadComponent, Content.Shared.Examine.ExaminedEvent>(OnPadExamined); // Pirate
        SubscribeLocalEvent<CargoTelepadComponent, ComponentInit>(OnInit);
        SubscribeLocalEvent<CargoTelepadComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<CargoTelepadComponent, PowerChangedEvent>(OnTelepadPowerChange);
        // Shouldn't need re-anchored event
        SubscribeLocalEvent<CargoTelepadComponent, AnchorStateChangedEvent>(OnTelepadAnchorChange);
        SubscribeLocalEvent<FulfillCargoOrderEvent>(OnTelepadFulfillCargoOrder);
    }

    // Pirate: unlink events fire before the device link system removes the port.
    // Refresh once the link and all power transitions for the frame have settled.
    private readonly HashSet<EntityUid> _changedDestinations = new();

    private void OnReceiverLinked(Entity<CargoOrderConsoleComponent> console, ref NewLinkEvent args)
        => QueueDestinationRefresh(console.Owner);

    private void OnReceiverDisconnected(Entity<CargoOrderConsoleComponent> console, ref PortDisconnectedEvent args)
        => QueueDestinationRefresh(console.Owner);

    private void QueueDestinationRefresh(EntityUid uid)
    {
        if (_station.GetOwningStation(uid) is { } station)
            _changedDestinations.Add(station);
    }

    // Pirate: queue one record per order, not one reference to the same batch per crate.
    private void OnTelepadFulfillCargoOrder(ref FulfillCargoOrderEvent args)
    {
        if (!TryComp<CargoTelepadComponent>(args.Destination, out var tele)
            || !CanDeliverTo(args.OrderConsole.Owner, args.Station.Owner, args.Destination))
            return;

        tele.DispatchStation = args.Station.Owner;
        tele.DispatchConsole = args.OrderConsole.Owner;
        if (tele.CurrentOrders.Count == 0)
            tele.Accumulator = tele.Delay;
        tele.CurrentOrders.Add(args.Order);
        args.Handled = true;
        args.FulfillmentEntity = args.Destination;
    }

    private void UpdateTelepad(float frameTime)
    {
        var query = EntityQueryEnumerator<CargoTelepadComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var comp, out var xform))
        {
            // Don't EntityQuery for it as it's not required.
            TryComp<AppearanceComponent>(uid, out var appearance);

            // Pirate: never dispatch to a moved, detached, or unpowered receiver.
            if (comp.CurrentOrders.Count > 0 && !IsOriginalLink((uid, comp)))
            {
                RefundPending(comp);
                continue; // Never dispatch an orphaned order, even if the bank is unavailable.
            }

            if (!xform.Anchored || !this.IsPowered(uid, EntityManager))
                continue;

            if (comp.CurrentState == CargoTelepadState.Unpowered)
            {
                comp.CurrentState = CargoTelepadState.Idle;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Idle, appearance);
                QueueDestinationRefresh(uid); // Pirate
                comp.Accumulator = comp.Delay;
                continue;
            }

            comp.Accumulator -= frameTime;

            // Uhh listen teleporting takes time and I just want the 1 float.
            if (comp.Accumulator > 0f)
            {
                comp.CurrentState = CargoTelepadState.Idle;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Idle, appearance);
                continue;
            }

            if (comp.CurrentOrders.Count == 0) // Pirate
            {
                comp.Accumulator += comp.Delay;
                continue;
            }

            var currentOrder = comp.CurrentOrders.First();
            if (FulfillOrder(currentOrder, currentOrder.Account, xform.Coordinates, comp.PrinterOutput, comp.DispatchStation))
            {
                _audio.PlayPvs(_audio.ResolveSound(comp.TeleportSound), uid, AudioParams.Default.WithVolume(-8f));

                if (++currentOrder.NumDispatched >= currentOrder.OrderQuantity) // Pirate
                {
                    if (currentOrder.GoobPrepaid && comp.DispatchStation is { } station)
                        SettleTelepadOrder(station, currentOrder);
                    comp.CurrentOrders.RemoveAt(0);
                }

                QueueDestinationRefresh(uid); // Pirate
                comp.CurrentState = CargoTelepadState.Teleporting;
                _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Teleporting, appearance);
            }

            comp.Accumulator += comp.Delay;
        }

        // Pirate
        foreach (var station in _changedDestinations)
        {
            if (!TerminatingOrDeleted(station))
                UpdateOrders(station);
        }
        _changedDestinations.Clear();
    }

    private void OnInit(EntityUid uid, CargoTelepadComponent telepad, ComponentInit args)
    {
        _linker.EnsureSinkPorts(uid, telepad.ReceiverPort);
    }

    // Pirate: a failed shipment refunds only the undelivered part, once.
    private void OnShutdown(Entity<CargoTelepadComponent> ent, ref ComponentShutdown args)
        => RefundPending(ent.Comp);

    private void SetEnabled(EntityUid uid, CargoTelepadComponent component, ApcPowerReceiverComponent? receiver = null,
        TransformComponent? xform = null)
    {
        // False due to AllCompsOneEntity test where they may not have the powerreceiver.
        if (!Resolve(uid, ref receiver, ref xform, false))
            return;

        var disabled = !receiver.Powered || !xform.Anchored;

        // Setting idle state should be handled by Update();
        if (!disabled) // Pirate: Update handles resuming power.
            return;

        TryComp<AppearanceComponent>(uid, out var appearance);
        if (component.CurrentState != CargoTelepadState.Unpowered) // Pirate
            QueueDestinationRefresh(uid);
        component.CurrentState = CargoTelepadState.Unpowered;
        _appearance.SetData(uid, CargoTelepadVisuals.State, CargoTelepadState.Unpowered, appearance);
    }

    private void OnTelepadPowerChange(EntityUid uid, CargoTelepadComponent component, ref PowerChangedEvent args)
    {
        SetEnabled(uid, component);
    }

    private void OnTelepadAnchorChange(EntityUid uid, CargoTelepadComponent component, ref AnchorStateChangedEvent args)
    {
        SetEnabled(uid, component);
    }
}