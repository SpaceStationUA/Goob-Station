// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Trauma.Projectiles;
using Content.Shared.Projectiles;
using Robust.Shared.GameStates;
using Robust.Shared.Network;
using ProjectileState = Content.Shared.Projectiles.ProjectileComponent.ProjectileComponent_AutoState;
using ShooterState = Content.Shared._Trauma.Projectiles.PredictedShooterComponent.PredictedShooterComponent_AutoState;

namespace Content.Shared._Pirate.Weapons;

public sealed class ProjectileStateSystem : EntitySystem
{
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<ProjectileComponent, ComponentGetState>(OnGetState);
        SubscribeLocalEvent<ProjectileComponent, ComponentHandleState>(OnHandleState);
        SubscribeLocalEvent<PredictedShooterComponent, ComponentGetState>(OnGetShooterState);
        SubscribeLocalEvent<PredictedShooterComponent, ComponentHandleState>(OnHandleShooterState);
    }

    private void OnGetState(Entity<ProjectileComponent> ent, ref ComponentGetState args)
    {
        var comp = ent.Comp;
        args.State = new ProjectileState
        {
            Angle = comp.Angle,
            Shooter = TryGetNetEntity(comp.Shooter, out var shooter) ? shooter : null,
            Weapon = TryGetNetEntity(comp.Weapon, out var weapon) ? weapon : null,
            IgnoreShooter = comp.IgnoreShooter,
            IgnoredEntities = _net.IsClient ? new(comp.IgnoredEntities) : comp.IgnoredEntities,
        };
    }

    private void OnHandleState(Entity<ProjectileComponent> ent, ref ComponentHandleState args)
    {
        if (args.Current is not ProjectileState state)
            return;

        ent.Comp.Angle = state.Angle;
        ent.Comp.Shooter = EnsureEntity<ProjectileComponent>(state.Shooter, ent);
        ent.Comp.Weapon = EnsureEntity<ProjectileComponent>(state.Weapon, ent);
        ent.Comp.IgnoreShooter = state.IgnoreShooter;
        if (!ReferenceEquals(ent.Comp.IgnoredEntities, state.IgnoredEntities))
        {
            ent.Comp.IgnoredEntities.Clear();
            ent.Comp.IgnoredEntities.AddRange(state.IgnoredEntities);
        }
    }

    private void OnGetShooterState(Entity<PredictedShooterComponent> ent, ref ComponentGetState args)
    {
        args.State = new ShooterState
        {
            Shooter = TryGetNetEntity(ent.Comp.Shooter, out var shooter) ? shooter.Value : NetEntity.Invalid,
        };
    }

    private void OnHandleShooterState(Entity<PredictedShooterComponent> ent, ref ComponentHandleState args)
    {
        if (args.Current is ShooterState state)
            ent.Comp.Shooter = EnsureEntity<PredictedShooterComponent>(state.Shooter, ent);
    }
}
