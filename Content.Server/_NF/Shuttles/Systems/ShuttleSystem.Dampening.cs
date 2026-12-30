// New Frontiers - This file is licensed under AGPLv3
// Copyright (c) 2024 New Frontiers Contributors
// See AGPLv3.txt for details.
using Content.Server.Shuttles.Components;
using Content.Shared.Shuttles.Components; // Pirate
using Content.Shared._NF.Shuttles.Events;

namespace Content.Server.Shuttles.Systems;

public sealed partial class ShuttleSystem
{
    private void InitializeNf()
    {
        Subs.BuiEvents<ShuttleConsoleComponent>(ShuttleConsoleUiKey.Key, subs => // Pirate
            subs.Event<SetInertiaDampeningRequest>(OnSetInertiaDampening));
    }

    private bool SetInertiaDampening(Entity<ShuttleComponent> shuttle, InertiaDampeningMode mode)
    {
        var (uid, comp) = shuttle;

        if (mode == InertiaDampeningMode.None)
        {
            _console.RefreshShuttleConsoles(uid);
            return false;
        }

        comp.BodyModifier = comp.DampingModifiers[mode];

        if (comp.DampingModifier != 0)
            comp.DampingModifier = comp.BodyModifier;

        _console.RefreshShuttleConsoles(uid);
        return true;
    }

    private void OnSetInertiaDampening(EntityUid uid, ShuttleConsoleComponent component, SetInertiaDampeningRequest args)
    {
        var targetShuttle = Transform(uid).GridUid;

        // Pirate: drone consoles cache a helm, not a shuttle grid.
        if (TryComp(uid, out DroneConsoleComponent? drone))
        {
            if (drone.Entity is not { } helm || !TryComp(helm, out ShuttleConsoleComponent? targetConsole))
                return;

            component = targetConsole;
            targetShuttle = Transform(helm).GridUid;
        }

        if (targetShuttle != null)
            targetShuttle = ResolveFTLShuttle(targetShuttle.Value);

        if (!TryComp(targetShuttle, out ShuttleComponent? shuttleComponent))
            return;

        if (!shuttleComponent.DampingModifiers.ContainsKey(args.Mode)) // Pirate
            return;

        if (SetInertiaDampening((targetShuttle.Value, shuttleComponent), args.Mode)
            && args.Mode != InertiaDampeningMode.None)
            component.DampeningMode = args.Mode;
    }

    public InertiaDampeningMode NfGetInertiaDampeningMode(EntityUid entity)
    {
        // Pirate: the leading deck owns the requested mode and physics.
        if (Transform(entity).GridUid is not { } grid || !TryComp(ResolveFTLShuttle(grid), out ShuttleComponent? shuttle))
            return InertiaDampeningMode.Dampen;

        if (shuttle.BodyModifier >= shuttle.DampingModifiers[InertiaDampeningMode.Anchor])
            return InertiaDampeningMode.Anchor;

        if (shuttle.BodyModifier <= shuttle.DampingModifiers[InertiaDampeningMode.Cruise])
            return InertiaDampeningMode.Cruise;

        return InertiaDampeningMode.Dampen;
    }

    public void NfSetPowered(EntityUid uid, ShuttleConsoleComponent component, bool powered)
    {
        if (Transform(uid).GridUid is not { } grid)
            return;

        var targetShuttle = ResolveFTLShuttle(grid); // Pirate
        if (!TryComp(targetShuttle, out ShuttleComponent? shuttleComponent))
            return;

        // Update dampening physics without adjusting requested mode.
        if (!powered)
            SetInertiaDampening((targetShuttle, shuttleComponent), InertiaDampeningMode.Anchor);
        else
        {
            // Update our dampening mode if we need to.
            var currentDampening = NfGetInertiaDampeningMode(uid);
            if (currentDampening != component.DampeningMode)
                SetInertiaDampening((targetShuttle, shuttleComponent), component.DampeningMode);
        }
    }
}
