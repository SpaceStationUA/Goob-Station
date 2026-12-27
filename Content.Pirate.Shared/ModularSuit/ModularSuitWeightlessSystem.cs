// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared.Gravity;
using Robust.Shared.GameStates;

namespace Content.Pirate.Shared.ModularSuit;

/// <summary>The temporary pulse and the toggleable MOD module can expire independently.</summary>
[RegisterComponent, NetworkedComponent]
public sealed partial class ModularSuitWeightlessComponent : Component;

public sealed class ModularSuitWeightlessSystem : EntitySystem
{
    [Dependency] private readonly SharedGravitySystem _gravity = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ModularSuitWeightlessComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ModularSuitWeightlessComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ModularSuitWeightlessComponent, IsWeightlessEvent>(OnWeightless);
    }

    private void OnStartup(Entity<ModularSuitWeightlessComponent> ent, ref ComponentStartup args)
        => Refresh(ent.Owner);

    private void OnShutdown(Entity<ModularSuitWeightlessComponent> ent, ref ComponentShutdown args)
        => Refresh(ent.Owner);

    private void Refresh(EntityUid uid)
    {
        if (!TerminatingOrDeleted(uid) && TryComp<GravityAffectedComponent>(uid, out var gravity))
            _gravity.RefreshWeightless((uid, gravity));
    }

    private void OnWeightless(Entity<ModularSuitWeightlessComponent> ent, ref IsWeightlessEvent args)
    {
        if (ent.Comp.LifeStage > ComponentLifeStage.Running)
            return;

        args.IsWeightless = true;
        args.Handled = true;
    }
}
