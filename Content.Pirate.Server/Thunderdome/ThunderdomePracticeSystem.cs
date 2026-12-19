// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using Content.Goobstation.Shared.MisandryBox.Thunderdome;
using Content.Shared._Shitmed.Weapons.Ranged.Events;
using Content.Shared.Damage.Systems;
using Content.Shared.Ghost;
using Content.Shared.Popups;
using Robust.Shared.EntitySerialization;
using Robust.Shared.EntitySerialization.Systems;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Timing;
using Robust.Shared.Utility;

namespace Content.Pirate.Server.Thunderdome;

[RegisterComponent]
public sealed partial class ThunderdomeDummyComponent : Component
{
    public TimeSpan? ResetAt;
}

public sealed class ThunderdomePracticeSystem : EntitySystem
{
    [Dependency] private readonly MapLoaderSystem _loader = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly DamageableSystem _damage = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ThunderdomePracticeRequest>(OnRequest);
        SubscribeLocalEvent<ThunderdomePlayerComponent, ComponentShutdown>(OnLeave);
        SubscribeLocalEvent<ThunderdomePlayerComponent, GunShotBodyEvent>(OnShoot);
        SubscribeLocalEvent<ThunderdomeDummyComponent, DamageChangedEvent>(OnDamage);
    }

    private void OnRequest(ref ThunderdomePracticeRequest args)
    {
        if (!_loader.TryLoadMap(new ResPath("/Maps/_Pirate/Nonstations/thunderdome-range.yml"),
                out var map, out var grids, DeserializationOptions.Default with { InitializeMaps = true }))
            return;

        if (grids.Count != 1)
        {
            QueueDel(map.Value.Owner);
            return;
        }

        args.Map = map.Value.Owner;
        args.Coordinates = new EntityCoordinates(grids.Single().Owner, 4.5f, 2.5f);
    }

    private void OnLeave(Entity<ThunderdomePlayerComponent> ent, ref ComponentShutdown args)
    {
        if (ent.Comp.PracticeMap is not { } map || TerminatingOrDeleted(map) ||
            !TryComp<MapComponent>(map, out var lane))
            return;

        // TemporaryMindSystem restores the observer at the fighter's coordinates.
        // Return observers to the main arena before the private map disappears.
        if (TryComp<ThunderdomeRuleComponent>(ent.Comp.RuleEntity, out var rule) && rule.ArenaMap is { } arena)
        {
            var ghosts = EntityQueryEnumerator<GhostComponent, TransformComponent>();
            while (ghosts.MoveNext(out var uid, out _, out var xform))
            {
                if (xform.MapID == lane.MapId && !TerminatingOrDeleted(uid))
                    _transform.SetMapCoordinates(uid, new MapCoordinates(0, 0, arena));
            }
        }

        QueueDel(map);
    }

    private void OnShoot(Entity<ThunderdomePlayerComponent> ent, ref GunShotBodyEvent args)
    {
        if (ent.Comp.PracticeMap == null)
            return;

        _popup.PopupEntity(Loc.GetString("thunderdome-practice-spread",
            ("angle", Math.Round(args.Gun.CurrentAngle.Degrees, 2))), ent.Owner, ent.Owner);
    }

    private void OnDamage(Entity<ThunderdomeDummyComponent> ent, ref DamageChangedEvent args)
    {
        if (args.DamageIncreased)
            ent.Comp.ResetAt = _timing.CurTime + TimeSpan.FromSeconds(5);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);
        var query = EntityQueryEnumerator<ThunderdomeDummyComponent>();
        while (query.MoveNext(out var uid, out var dummy))
        {
            if (dummy.ResetAt is not { } time || _timing.CurTime < time)
                continue;

            dummy.ResetAt = null;
            _damage.SetAllDamage(uid, 0);
        }
    }
}
