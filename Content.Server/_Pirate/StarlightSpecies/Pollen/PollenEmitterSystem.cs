// Pirate: preserve Starlight's pollen lifetime, merge radius and emission intervals with native botany.
using Content.Server.Botany.Components;
using Content.Shared._Pirate.StarlightSpecies.Pollen.Components;
using Content.Shared.Storage.Components;
using Robust.Shared.Containers;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.StarlightSpecies.Pollen;

[RegisterComponent, AutoGenerateComponentPause]
public sealed partial class PollenMarkerComponent : Component
{
    public string ScentId = string.Empty;
    public bool IsPollen => true;
    public EntityUid? ContainedIn;
    [AutoPausedField] public TimeSpan ExpiresAt;
}

public sealed class PollenEmitterSystem : EntitySystem
{
    [Dependency] private readonly PollenCatalogSystem _catalog = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly SharedContainerSystem _containers = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;

    private EntityQuery<PollenMarkerComponent> _markerQuery;
    private EntityQuery<EmitPollenComponent> _emitterQuery;
    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<PlantHolderComponent> _plantHolderQuery;
    private EntityQuery<EntityStorageComponent> _storageQuery;
    private EntityQuery<MetaDataComponent> _metaQuery;

    private readonly PriorityQueue<EntityUid, TimeSpan> _markerQueue = new();
    private readonly PriorityQueue<EntityUid, TimeSpan> _emitterQueue = new();
    private readonly HashSet<EntityUid> _queuedMarkers = new();
    private readonly HashSet<EntityUid> _queuedEmitters = new();
    private bool _seeded;

    public override void Initialize()
    {
        SubscribeLocalEvent<ProduceComponent, MapInitEvent>(OnProduce);
        SubscribeLocalEvent<PlantHolderComponent, MapInitEvent>(OnTray);
        SubscribeLocalEvent<PollenMarkerComponent, ComponentStartup>(OnMarkerStartup);
        SubscribeLocalEvent<EmitPollenComponent, ComponentStartup>(OnEmitterStartup);

        _markerQuery = GetEntityQuery<PollenMarkerComponent>();
        _emitterQuery = GetEntityQuery<EmitPollenComponent>();
        _xformQuery = GetEntityQuery<TransformComponent>();
        _plantHolderQuery = GetEntityQuery<PlantHolderComponent>();
        _storageQuery = GetEntityQuery<EntityStorageComponent>();
        _metaQuery = GetEntityQuery<MetaDataComponent>();
    }

    private void OnProduce(Entity<ProduceComponent> ent, ref MapInitEvent args)
    {
        if (MetaData(ent).EntityPrototype is { } proto && _catalog.TryGetProduce(proto.ID, out _))
            EnsureComp<EmitPollenComponent>(ent).PollenId = proto.ID;
    }

    private void OnTray(Entity<PlantHolderComponent> ent, ref MapInitEvent args) => EnsureComp<EmitPollenComponent>(ent);

    private void OnMarkerStartup(Entity<PollenMarkerComponent> ent, ref ComponentStartup args)
    {
        EnqueueMarker(ent.Owner, ent.Comp.ExpiresAt);
    }

    private void OnEmitterStartup(Entity<EmitPollenComponent> ent, ref ComponentStartup args)
    {
        EnqueueEmitter(ent.Owner, ent.Comp.NextEmitTime);
    }

    private void EnqueueMarker(EntityUid uid, TimeSpan expiresAt)
    {
        if (_queuedMarkers.Add(uid))
            _markerQueue.Enqueue(uid, expiresAt);
    }

    private void EnqueueEmitter(EntityUid uid, TimeSpan nextEmitTime)
    {
        if (_queuedEmitters.Add(uid))
            _emitterQueue.Enqueue(uid, nextEmitTime);
    }

    public EntityUid? GetAirtightContainer(TransformComponent xform)
    {
        var owner = xform.Owner;
        while (_containers.TryGetContainingContainer(owner, out var container))
        {
            owner = container.Owner;
            if (_storageQuery.TryGetComponent(owner, out var storage) && storage.Airtight && !storage.Open)
                return owner;
        }
        return null;
    }

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;

        // Seed any entities that existed before this system subscribed to component lifecycle events.
        if (!_seeded)
        {
            _seeded = true;

            var markers = AllEntityQuery<PollenMarkerComponent>();
            while (markers.MoveNext(out var marker, out var info))
                EnqueueMarker(marker, info.ExpiresAt);

            var emitters = AllEntityQuery<EmitPollenComponent>();
            while (emitters.MoveNext(out var uid, out var emitter))
                EnqueueEmitter(uid, emitter.NextEmitTime);
        }

        while (_markerQueue.TryPeek(out var marker, out var markerTime) && markerTime <= now)
        {
            _markerQueue.Dequeue();
            _queuedMarkers.Remove(marker);

            if (!_markerQuery.TryGetComponent(marker, out var info))
                continue;

            // Paused entities are skipped by the original component query. Keep a cheap one-tick recheck
            // scheduled so it resumes correctly after unpause shifts the AutoPausedField timestamp.
            if (_metaQuery.TryGetComponent(marker, out var meta) && meta.EntityPaused)
            {
                EnqueueMarker(marker, now + TimeSpan.FromTicks(1));
                continue;
            }

            if (now >= info.ExpiresAt)
            {
                QueueDel(marker);
                continue;
            }

            // Timestamp moved later (merged marker, pause shift, or external mutation): follow the live value.
            EnqueueMarker(marker, info.ExpiresAt);
        }

        while (_emitterQueue.TryPeek(out var uid, out var emitTime) && emitTime <= now)
        {
            _emitterQueue.Dequeue();
            _queuedEmitters.Remove(uid);

            if (!_emitterQuery.TryGetComponent(uid, out var emitter))
                continue;

            if (_metaQuery.TryGetComponent(uid, out var meta) && meta.EntityPaused)
            {
                EnqueueEmitter(uid, now + TimeSpan.FromTicks(1));
                continue;
            }

            if (!_xformQuery.TryGetComponent(uid, out var xform))
                continue;

            if (emitter.NextEmitTime == TimeSpan.Zero)
                emitter.NextEmitTime = now + RollDelay(emitter);
            if (now < emitter.NextEmitTime)
            {
                // Timestamp moved later (pause shift, benchmark stagger, or external mutation).
                EnqueueEmitter(uid, emitter.NextEmitTime);
                continue;
            }

            emitter.NextEmitTime = now + RollDelay(emitter);
            EnqueueEmitter(uid, emitter.NextEmitTime);

            var pollenId = emitter.PollenId;
            if (pollenId == null && _plantHolderQuery.TryGetComponent(uid, out var tray) && !tray.Dead && tray.Seed != null)
            {
                foreach (var product in tray.Seed.ProductPrototypes)
                    if (_catalog.TryGetProduce(product, out _))
                    {
                        pollenId = product;
                        break;
                    }
            }
            if (pollenId == null)
                continue;

            var position = _transform.GetMapCoordinates(xform);
            var containedIn = GetAirtightContainer(xform);
            if (emitter.LastMarkerEntity is { } lastMarker &&
                _markerQuery.TryGetComponent(lastMarker, out var previous) &&
                previous.ScentId == pollenId && previous.ContainedIn == containedIn &&
                position.InRange(_transform.GetMapCoordinates(lastMarker), emitter.MergeRadius))
            {
                previous.ExpiresAt = now + TimeSpan.FromSeconds(emitter.PollenLifetime);
                continue;
            }

            var marker = Spawn(null, position);
            var pollen = AddComp<PollenMarkerComponent>(marker);
            pollen.ScentId = pollenId;
            pollen.ContainedIn = containedIn;
            pollen.ExpiresAt = now + TimeSpan.FromSeconds(emitter.PollenLifetime);
            emitter.LastMarkerEntity = marker;
        }
    }

    private TimeSpan RollDelay(EmitPollenComponent emitter)
    {
        var variance = emitter.EmitInterval * emitter.EmitIntervalVariance;
        return TimeSpan.FromSeconds(Math.Max(emitter.MinEmitInterval,
            emitter.EmitInterval + _random.NextFloat(-variance, variance)));
    }
}
