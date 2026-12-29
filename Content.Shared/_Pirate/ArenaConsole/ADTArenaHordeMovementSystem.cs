// SPDX-License-Identifier: AGPL-3.0-or-later
// Pirate port of AdventureTimeSS14/space_station_ADT, Inconnu Arena (8393b608).

using Content.Shared._Pirate.ArenaConsole.Components;
using Content.Shared.Movement.Systems;

namespace Content.Shared._Pirate.ArenaConsole;

public sealed class ADTArenaHordeMovementSystem : EntitySystem
{
    [Dependency] private MovementSpeedModifierSystem _speed = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ADTArenaHordeSurvivorComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshSpeed);
        SubscribeLocalEvent<ADTArenaHordeSurvivorComponent, AfterAutoHandleStateEvent>(OnHandleState);
    }

    private void OnRefreshSpeed(Entity<ADTArenaHordeSurvivorComponent> ent, ref RefreshMovementSpeedModifiersEvent args)
    {
        args.ModifySpeed(ent.Comp.SpeedModifier, ent.Comp.SpeedModifier);
    }

    private void OnHandleState(Entity<ADTArenaHordeSurvivorComponent> ent, ref AfterAutoHandleStateEvent args)
    {
        _speed.RefreshMovementSpeedModifiers(ent.Owner);
    }
}
