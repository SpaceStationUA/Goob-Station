// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate: Omu #1309 (Cosmatic Drift).

using Content.Shared.Alert;
using Content.Shared.Interaction.Events;

namespace Content.Shared._Pirate.Administration.Ghost;

public sealed class AdminGhostInteractionSystem : EntitySystem
{
    [Dependency] private readonly AlertsSystem _alerts = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<AdminGhostComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<AdminGhostComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<AdminGhostComponent, InteractionAttemptEvent>(OnAttempt);
        SubscribeLocalEvent<AdminGhostComponent, ToggleInteractionEvent>(OnToggle);
    }

    private void OnStartup(Entity<AdminGhostComponent> ent, ref ComponentStartup args)
    {
        UpdateAlert(ent);
    }

    private void OnShutdown(Entity<AdminGhostComponent> ent, ref ComponentShutdown args)
    {
        if (!TerminatingOrDeleted(ent.Owner))
            _alerts.ClearAlert(ent.Owner, ent.Comp.InteractionAlert);
    }

    private void OnAttempt(Entity<AdminGhostComponent> ent, ref InteractionAttemptEvent args)
    {
        // AGhostCommand uses CanGhostInteract to distinguish the admin ghost when returning to the body.
        if (ent.Comp.BlockInteraction)
            args.Cancelled = true;
    }

    private void OnToggle(Entity<AdminGhostComponent> ent, ref ToggleInteractionEvent args)
    {
        if (args.Handled || args.User != ent.Owner)
            return;

        args.Handled = true;
        ent.Comp.BlockInteraction = !ent.Comp.BlockInteraction;
        UpdateAlert(ent);
        Dirty(ent);
    }

    private void UpdateAlert(Entity<AdminGhostComponent> ent)
    {
        _alerts.ShowAlert(ent.Owner, ent.Comp.InteractionAlert, (short) (ent.Comp.BlockInteraction ? 1 : 0));
    }
}
