using Content.Shared.Item.ItemToggle.Components;
using Content.Shared.Psionics.Glimmer;
using Robust.Shared.Map;
using Robust.Shared.Timing;

namespace Content.Server.Psionics.Glimmer;

/// <summary>
/// Reads the glimmer disturbance of every tracked source around the detector.
/// The reading is the sum of all sources in range, and a source is felt less the farther it is.
/// </summary>
public sealed class DisturbanceDetectorSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _xform = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly GlimmerDisturbanceSystem _disturbance = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<DisturbanceDetectorComponent, ItemToggledEvent>(OnToggled);
    }

    private void OnToggled(Entity<DisturbanceDetectorComponent> ent, ref ItemToggledEvent args)
    {
        if (args.Activated || ent.Comp.Reading == 0f)
            return;

        ent.Comp.Reading = 0f;
        Dirty(ent);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<DisturbanceDetectorComponent, ItemToggleComponent, TransformComponent>();

        while (query.MoveNext(out var uid, out var detector, out var toggle, out var xform))
        {
            if (!toggle.Activated || detector.NextScan > curTime)
                continue;

            detector.NextScan = curTime + detector.Interval;

            var reading = GetLevel(xform.Coordinates, detector.Range, detector.Attenuation);
            if (reading == detector.Reading)
                continue;

            detector.Reading = reading;
            Dirty(uid, detector);
        }
    }

    /// <summary>
    /// Sums the disturbance of all sources in range of the given position.
    /// Each source counts as glimmer / (1 + attenuation * distance)^2.
    /// </summary>
    public float GetLevel(EntityCoordinates from, float range, float attenuation)
    {
        if (range <= 0f)
            return 0f;

        var origin = _xform.ToMapCoordinates(from);
        var rangeSquared = range * range;
        var total = 0f;

        var query = EntityQueryEnumerator<GlimmerDisturbanceComponent, TransformComponent>();
        while (query.MoveNext(out var disturbance, out var xform))
        {
            if (xform.MapID != origin.MapId)
                continue;

            var distanceSquared = (_xform.GetWorldPosition(xform) - origin.Position).LengthSquared();
            if (distanceSquared > rangeSquared)
                continue;

            var scale = 1f + attenuation * MathF.Sqrt(distanceSquared);
            total += (float) _disturbance.GetCurrentAmount(disturbance) / (scale * scale);
        }

        return total;
    }
}
