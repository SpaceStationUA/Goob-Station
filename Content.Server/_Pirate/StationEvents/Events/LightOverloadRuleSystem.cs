// SPDX-License-Identifier: MIT
// Adapted from Moffstation #1573, c76ab7b2. Use the blinking variant and restore power automatically.

using Content.Server.Light.EntitySystems;
using Content.Server.Pinpointer;
using Content.Server.Power.Components;
using Content.Server.Power.EntitySystems;
using Content.Server.StationEvents.Events;
using Content.Shared._Pirate.MalfAI;
using Content.Shared.GameTicking.Components;
using Content.Shared.Light.Components;
using Content.Shared.Station.Components;
using Robust.Shared.Random;
using Robust.Shared.Utility;

namespace Content.Server._Pirate.StationEvents.Events;

[RegisterComponent, Access(typeof(LightOverloadRuleSystem))]
public sealed partial class LightOverloadRuleComponent : Component
{
    public EntityUid? Breaker;
    public readonly List<(EntityUid Lamp, TimeSpan At)> Failures = new();
}

public sealed class LightOverloadRuleSystem : StationEventSystem<LightOverloadRuleComponent>
{
    [Dependency] private readonly ApcSystem _apc = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly NavMapSystem _navMap = default!;
    [Dependency] private readonly PoweredLightSystem _lights = default!;

    protected override void Started(EntityUid uid, LightOverloadRuleComponent component,
        GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);
        if (!TryGetRandomStation(out var station))
            return;

        var candidates = new List<Entity<ApcComponent>>();
        var query = EntityQueryEnumerator<ApcComponent, TransformComponent>();
        while (query.MoveNext(out var id, out var apc, out var xform))
        {
            if (apc.MainBreakerEnabled && !apc.TripFlag && xform.Anchored &&
                HasComp<PowerNetworkBatteryComponent>(id) && !HasComp<MalfAiApcSiphonedComponent>(id) &&
                CompOrNull<StationMemberComponent>(xform.GridUid)?.Station == station)
                candidates.Add((id, apc));
        }

        if (candidates.Count == 0)
            return;

        var selected = RobustRandom.Pick(candidates);
        _apc.ApcToggleBreaker(selected.Owner, selected.Comp);
        if (selected.Comp.MainBreakerEnabled)
            return;

        component.Breaker = selected.Owner;
        var transform = Transform(selected.Owner);
        // The donor ESEffectSparks ignites gas. Use the visual-only effect here.
        SpawnAttachedTo("PirateOverloadSparks", transform.Coordinates);
        var location = FormattedMessage.RemoveMarkupPermissive(_navMap.GetNearestBeaconString(selected.Owner));
        ChatSystem.DispatchStationAnnouncement(station.Value,
            Loc.GetString("pirate-light-overload-announcement", ("location", location)),
            playDefaultSound: true, colorOverride: Color.Yellow);

        foreach (var lamp in _lookup.GetEntitiesInRange<PoweredLightComponent>(transform.Coordinates, 12f))
        {
            var lightTransform = Transform(lamp.Owner);
            if (!lightTransform.Anchored || lightTransform.GridUid != transform.GridUid)
                continue;

            // Independent rolls let a lamp blink before burning out. Limit the repair work to three bulbs.
            if (component.Failures.Count < 3 && RobustRandom.Prob(0.1f))
                component.Failures.Add((lamp.Owner, Timing.CurTime + TimeSpan.FromSeconds(RobustRandom.NextFloat(0f, 5f))));

            if (!HasComp<BlinkingPoweredLightComponent>(lamp.Owner) && RobustRandom.Prob(0.4f))
            {
                var blink = AddComp<BlinkingPoweredLightComponent>(lamp.Owner);
                blink.StopBlinkingTime = Timing.CurTime + TimeSpan.FromSeconds(30);
                Dirty(lamp.Owner, blink);
            }
        }
    }

    protected override void ActiveTick(EntityUid uid, LightOverloadRuleComponent component,
        GameRuleComponent gameRule, float frameTime)
    {
        // If someone restored power first, any later shutdown is theirs to manage.
        if (component.Breaker is { } id && (!TryComp<ApcComponent>(id, out var apc) ||
            apc.MainBreakerEnabled || apc.TripFlag || !Transform(id).Anchored))
            component.Breaker = null;

        for (var i = component.Failures.Count - 1; i >= 0; i--)
        {
            var (lamp, at) = component.Failures[i];
            if (Timing.CurTime < at)
                continue;

            component.Failures.RemoveAt(i);
            if (TryComp<PoweredLightComponent>(lamp, out var light) && Transform(lamp).Anchored &&
                _lights.TryDestroyBulb(lamp, light) && RobustRandom.Prob(0.5f))
                SpawnAttachedTo("PirateOverloadSparks", Transform(lamp).Coordinates);
        }
    }

    protected override void Ended(EntityUid uid, LightOverloadRuleComponent component,
        GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        component.Failures.Clear();
        if (component.Breaker is { } id && TryComp<ApcComponent>(id, out var apc) &&
            !apc.MainBreakerEnabled && !apc.TripFlag && Transform(id).Anchored &&
            HasComp<PowerNetworkBatteryComponent>(id))
        {
            if (TryComp<MalfAiApcSiphonedComponent>(id, out var siphoned))
            {
                // The siphon saved our temporary outage. Let its timer restore the pre-overload state.
                siphoned.OriginalBreakerState = true;
                Dirty(id, siphoned);
            }
            else
            {
                _apc.ApcToggleBreaker(id, apc);
            }
        }

        component.Breaker = null;
        base.Ended(uid, component, gameRule, args);
    }
}
