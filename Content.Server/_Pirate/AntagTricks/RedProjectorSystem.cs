// SPDX-License-Identifier: AGPL-3.0-or-later
using System.Linq;
using System.Numerics;
using Content.Pirate.Common.Heretic;
using Content.Server.Popups;
using Content.Shared.Coordinates.Helpers;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class RedProjectorComponent : Component
{
    public EntityUid? Field;
}

[RegisterComponent]
public sealed partial class RedFieldSitesComponent : Component
{
    public readonly List<(Vector2 Position, TimeSpan Until)> Sites = new();
}

[ByRefEvent]
public readonly record struct HolosignPlacedEvent(EntityUid Sign);

public sealed class RedProjectorSystem : EntitySystem
{
    [Dependency] private readonly SharedMapSystem _map = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<RedProjectorComponent, BeforeHolosignUsedEvent>(BeforePlacement);
        SubscribeLocalEvent<RedProjectorComponent, HolosignPlacedEvent>(AfterPlacement);
    }

    private void BeforePlacement(Entity<RedProjectorComponent> ent, ref BeforeHolosignUsedEvent args)
    {
        var position = _transform.ToMapCoordinates(args.ClickLocation.SnapToGrid(EntityManager));
        if (!_map.TryFindGridAt(position, out var grid, out var gridComp))
        {
            args.Cancelled = true;
            return;
        }

        var coords = _transform.ToCoordinates(grid, position).SnapToGrid(gridComp);
        // Keep the cooldown in grid coordinates so it follows moving shuttles.
        if (Exists(ent.Comp.Field) ||
            TryComp<RedFieldSitesComponent>(coords.EntityId, out var sites)
            && sites.Sites.Any(s => s.Until > _timing.CurTime && Vector2.DistanceSquared(s.Position, coords.Position) <= 2.25f))
        {
            args.Cancelled = true;
            _popup.PopupEntity(Loc.GetString("pirate-red-field-blocked"), ent, args.User);
        }
    }

    private void AfterPlacement(Entity<RedProjectorComponent> ent, ref HolosignPlacedEvent args)
    {
        ent.Comp.Field = args.Sign;
        var coords = Transform(args.Sign).Coordinates;
        var sites = EnsureComp<RedFieldSitesComponent>(coords.EntityId).Sites;
        sites.RemoveAll(s => s.Until <= _timing.CurTime);
        sites.Add((coords.Position, _timing.CurTime + TimeSpan.FromSeconds(30)));
    }
}
