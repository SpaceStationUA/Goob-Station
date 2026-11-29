// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Threading;
using Content.Server._Pirate.CaptureTheFlag;
using Content.Shared.Fluids.Components;
using Content.Shared.Item;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Spawners;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Arenas;

public sealed class ArenaCleanupSystem : EntitySystem
{
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly IGameTiming _timing = default!;

    private static readonly TimeSpan SweepInterval = TimeSpan.FromSeconds(25);
    private static readonly TimeSpan DespawnDelay = TimeSpan.FromSeconds(10);

    private readonly HashSet<Entity<ItemComponent>> _items = [];
    private readonly HashSet<Entity<PuddleComponent>> _puddles = [];
    private readonly HashSet<EntityUid> _pending = [];
    private MapId _map;
    private TimeSpan _nextSweep;
    private TimeSpan _despawnAt;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<ItemComponent, EntGotInsertedIntoContainerMessage>(OnItemStored);
    }

    public void Start(MapId map, CancellationToken matchToken)
    {
        if (map == MapId.Nullspace)
            return;

        _map = map;
        _nextSweep = _timing.CurTime;
        matchToken.Register(Stop);
    }

    public override void Update(float frameTime)
    {
        if (_map == MapId.Nullspace)
            return;

        var now = _timing.CurTime;
        if (_pending.Count != 0 && now >= _despawnAt)
        {
            foreach (var uid in _pending)
            {
                if (CanSweep(uid))
                    QueueDel(uid);
            }

            _pending.Clear();
        }

        if (now < _nextSweep)
            return;

        _nextSweep = now + SweepInterval;
        _despawnAt = now + DespawnDelay;
        _lookup.GetEntitiesOnMap(_map, _items);
        _lookup.GetEntitiesOnMap(_map, _puddles);

        foreach (var (uid, _) in _items)
        {
            if (CanSweep(uid))
                _pending.Add(uid);
        }

        foreach (var (uid, _) in _puddles)
        {
            if (CanSweep(uid))
                _pending.Add(uid);
        }

        _items.Clear();
        _puddles.Clear();
    }

    private bool CanSweep(EntityUid uid)
    {
        if (TerminatingOrDeleted(uid) || !TryComp<TransformComponent>(uid, out var transform) ||
            transform.MapID != _map || _containers.IsEntityInContainer(uid) ||
            HasComp<TimedDespawnComponent>(uid) || HasComp<CaptureTheFlagFlagComponent>(uid))
            return false;

        return HasComp<PuddleComponent>(uid) || (!transform.Anchored && HasComp<ItemComponent>(uid));
    }

    private void OnItemStored(Entity<ItemComponent> ent, ref EntGotInsertedIntoContainerMessage args)
    {
        _pending.Remove(ent.Owner);
    }

    private void Stop()
    {
        _map = MapId.Nullspace;
        _pending.Clear();
    }
}
