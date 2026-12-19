using System.Numerics;
using Content.Goobstation.Shared.Overlays;
using Content.Pirate.Shared.Vampire.Components;
using Content.Pirate.Shared.Vampire.Components.Classes;
using Content.Shared._Pirate.CorticalBorer;
using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Light.Components;
using Content.Shared.Light.EntitySystems;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Server.GameTicking;
using Content.Shared.Shadowkin;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server.Shadowkin;

/// <summary>
/// Port of Starlight's Shadekin light sensitivity for the local Shadowkin.
/// Light is sampled from point lights around the mob; very dark rooms grant night vision,
/// bright rooms slow them down, and extreme light burns them.
/// </summary>
public sealed class ShadowkinLightSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AlertsSystem _alerts = default!;
    [Dependency] private readonly SharedActionsSystem _actions = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly ExamineSystemShared _examine = default!;
    [Dependency] private readonly DamageableSystem _damageable = default!;
    [Dependency] private readonly MovementSpeedModifierSystem _speed = default!;
    [Dependency] private readonly SharedContainerSystem _container = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedRoofSystem _roof = default!;
    [Dependency] private readonly MetaDataSystem _metadata = default!;
    [Dependency] private readonly GameTicker _ticker = default!;
    [Dependency] private readonly IPrototypeManager _prototypes = default!;

    private static readonly TimeSpan UpdateCooldown = TimeSpan.FromSeconds(1);
    private const float LightLookupRange = 20f;
    private readonly HashSet<Entity<PointLightComponent>> _nearbyLights = [];

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<ShadowkinComponent, ComponentStartup>(OnStartup);
        SubscribeLocalEvent<ShadowkinComponent, ComponentShutdown>(OnShutdown);
        SubscribeLocalEvent<ShadowkinComponent, RefreshMovementSpeedModifiersEvent>(OnRefreshMovementSpeedModifiers);
    }

    private void OnStartup(Entity<ShadowkinComponent> ent, ref ComponentStartup args)
    {
        ent.Comp.NextLightUpdate = TimeSpan.Zero;
        ent.Comp.LightState = ShadowkinLightState.Dark;
        ent.Comp.LightInitialized = false;

        if (TryComp<PassiveDamageComponent>(ent.Owner, out var passive))
            ent.Comp.PassiveDamageCap = passive.DamageCap;
    }

    private void OnShutdown(Entity<ShadowkinComponent> ent, ref ComponentShutdown args)
    {
        CleanupLightEffects(ent.Owner, ent.Comp);
    }

    /// <summary>
    /// Removes everything the light state applied, so a body that stops being light
    /// sensitive does not keep the alert, night vision, slowed speed or altered regen.
    /// </summary>
    private void CleanupLightEffects(EntityUid uid, ShadowkinComponent comp)
    {
        _alerts.ClearAlert(uid, comp.LightAlert);

        if (TryComp<PassiveDamageComponent>(uid, out var passive))
        {
            passive.AllowedStates = new List<MobState> { MobState.Alive };
            passive.Interval = 1f;
            passive.DamageCap = comp.PassiveDamageCap;
            Dirty(uid, passive);
        }

        if (comp.GrantedNightVision)
            TryRevokeNightVision(uid, comp);

        _speed.RefreshMovementSpeedModifiers(uid);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<ShadowkinComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!IsLightSensitive(uid))
            {
                // Keep the component so the effects return after the body changes back.
                if (comp.LightInitialized)
                {
                    comp.LightState = ShadowkinLightState.Dark;
                    comp.LightInitialized = false;
                    CleanupLightEffects(uid, comp);
                    comp.NextLightUpdate = curTime;
                }

                if (comp.GrantedNightVision)
                    TryRevokeNightVision(uid, comp);

                continue;
            }

            if (curTime < comp.NextLightUpdate)
                continue;

            // Stagger the first update so a group of Shadowkin spawning together
            // does not all run their light lookups on the same tick.
            if (comp.NextLightUpdate == TimeSpan.Zero)
            {
                comp.NextLightUpdate = curTime + UpdateCooldown * _random.NextDouble();
                continue;
            }

            comp.NextLightUpdate = curTime + UpdateCooldown;
            UpdateLight((uid, comp));
        }
    }

    private void UpdateLight(Entity<ShadowkinComponent> ent)
    {
        var exposure = GetLightExposure(ent);
        var state = GetState(ent.Comp, exposure);
        var stateChanged = state != ent.Comp.LightState;

        ent.Comp.LightState = state;

        _alerts.ShowAlert(ent.Owner, ent.Comp.LightAlert, (short) state);
        ToggleNightVision(ent.Owner, ent.Comp, state);

        if (!ent.Comp.LightInitialized || stateChanged)
        {
            SetPassiveBuff(ent.Owner, ent.Comp, state);
            _speed.RefreshMovementSpeedModifiers(ent.Owner);
            ent.Comp.LightInitialized = true;
        }

        if (state == ShadowkinLightState.Extreme)
            ApplyLightDamage(ent.Owner, 1f);
    }

    private bool IsLightSensitive(EntityUid uid)
    {
        return TryComp<HumanoidAppearanceComponent>(uid, out var humanoid)
            && humanoid.Species.Id is "Shadowkin" or "NeoKin";
    }

    /// <summary>
    /// Returns the accumulated light energy hitting the entity, using Starlight's
    /// quadratic attenuation curve.
    /// </summary>
    private float GetLightExposure(Entity<ShadowkinComponent> ent)
    {
        if (_container.IsEntityInContainer(ent.Owner))
            return 0f;

        var xform = Transform(ent.Owner);
        if (xform.MapID == MapId.Nullspace)
            return 0f;

        var worldPos = _transform.GetWorldPosition(xform);

        var shadeQuery = EntityQueryEnumerator<ShadegenComponent, TransformComponent>();
        while (shadeQuery.MoveNext(out _, out var shadegen, out var shadeXform))
        {
            if (shadeXform.MapID != xform.MapID)
                continue;

            if ((_transform.GetWorldPosition(shadeXform) - worldPos).LengthSquared()
                <= shadegen.Range * shadegen.Range)
                return 0f;
        }

        var exposure = 0f;
        var cap = GetMaxThreshold(ent.Comp);

        // Ambient map light is not a point light, but it still lights the room.
        // Scale it to the same threshold range; a black night map adds nothing.
        if (xform.MapUid is { } mapUid
            && TryComp<MapLightComponent>(mapUid, out var mapLight))
        {
            var ambient = GetAmbientColor(mapUid, mapLight);
            var brightness = MathF.Max(ambient.R, MathF.Max(ambient.G, ambient.B));

            if (TryGetRoofBrightness(xform, out var roofBrightness))
                brightness *= roofBrightness;

            exposure += brightness * cap;
        }

        if (exposure >= cap)
            return cap;

        var origin = new MapCoordinates(worldPos, xform.MapID);
        _lookup.GetEntitiesInRange(origin, LightLookupRange, _nearbyLights);
        foreach (var light in _nearbyLights)
        {
            var lightComp = light.Comp;

            if (!lightComp.Enabled
                || lightComp.Radius < 1f
                || lightComp.Energy <= 0f
                || lightComp.Color is { R: 0f, G: 0f, B: 0f }
                || lightComp.ContainerOccluded)
                continue;

            var (lightPos, lightRot) = _transform.GetWorldPositionRotation(light.Owner);
            if (lightComp.Offset != default)
                lightPos += lightRot.RotateVec(lightComp.Offset);

            var delta = worldPos - lightPos;
            var distanceSquared = delta.LengthSquared();
            var radiusSquared = lightComp.Radius * lightComp.Radius;
            if (distanceSquared >= radiusSquared)
                continue;

            var mask = GetMaskFactor(lightComp, delta, lightRot);
            if (mask <= 0f)
                continue;

            if (!_examine.InRangeUnOccluded(
                    new MapCoordinates(lightPos, xform.MapID),
                    origin,
                    lightComp.Radius,
                    null))
                continue;

            var attenuation = 1f - distanceSquared / radiusSquared;
            exposure += lightComp.Energy * mask * attenuation * attenuation;

            if (exposure >= cap)
                break;
        }

        _nearbyLights.Clear();
        return MathF.Min(exposure, cap);
    }

    // Match Robust's LightLevelSystem cone angles while keeping the Shadowkin attenuation curve.
    private float GetMaskFactor(SharedPointLightComponent light, Vector2 delta, Angle worldRotation)
    {
        if (light.LightMask is not { } id || !_prototypes.TryIndex(id, out var mask))
            return 1f;

        var relative = MathHelper.CloseTo(delta.LengthSquared(), 0f)
            ? Angle.Zero
            : Angle.FromWorldVec(delta) - SharedPointLightSystem.GetMaskWorldRotation(light, worldRotation);
        var factor = 0d;
        foreach (var cone in mask.LightCones)
        {
            var angle = Math.Abs(Angle.ShortestDistance(relative, cone.Direction).Theta);
            if (angle <= cone.InnerWidth.Theta)
                return 1f;
            if (angle >= cone.OuterWidth.Theta)
                continue;

            factor = Math.Max(factor, (cone.OuterWidth.Theta - angle) / (cone.OuterWidth.Theta - cone.InnerWidth.Theta));
        }

        return (float) factor;
    }

    private Color GetAmbientColor(EntityUid mapUid, MapLightComponent mapLight)
    {
        if (!TryComp<LightCycleComponent>(mapUid, out var cycle) || !cycle.Enabled)
            return mapLight.AmbientLightColor;

        var pausedTime = _metadata.GetPauseTime(mapUid);
        var time = (float) (_timing.CurTime + cycle.Offset - _ticker.RoundStartTimeSpan - pausedTime).TotalSeconds;
        return SharedLightCycleSystem.GetColor((mapUid, cycle), cycle.OriginalColor, time);
    }

    private bool TryGetRoofBrightness(TransformComponent xform, out float brightness)
    {
        brightness = 1f;

        if (xform.GridUid is not { } gridUid
            || !TryComp<MapGridComponent>(gridUid, out var grid))
            return false;

        Color? roofColor = null;

        if (TryComp<RoofComponent>(gridUid, out var roof))
        {
            var tile = _maps.LocalToTile(gridUid, grid, xform.Coordinates);
            roofColor = _roof.GetColor((gridUid, grid, roof), tile);
        }

        if (roofColor == null && TryComp<ImplicitRoofComponent>(gridUid, out var implicitRoof))
            roofColor = implicitRoof.Color;

        if (roofColor is not { } color)
            return false;

        brightness = MathF.Max(color.R, MathF.Max(color.G, color.B));
        return true;
    }

    private static ShadowkinLightState GetState(ShadowkinComponent comp, float exposure)
    {
        var state = ShadowkinLightState.Dark;

        foreach (var (threshold, candidate) in comp.LightThresholds)
        {
            if (exposure >= threshold.Float())
                state = candidate;
        }

        return state;
    }

    private static float GetMaxThreshold(ShadowkinComponent comp)
    {
        var max = 0f;
        foreach (var threshold in comp.LightThresholds.Keys)
            max = MathF.Max(max, threshold.Float());

        return max;
    }

    private void ToggleNightVision(EntityUid uid, ShadowkinComponent comp, ShadowkinLightState state)
    {
        if (state == ShadowkinLightState.Dark)
        {
            if (comp.GrantedNightVision && HasComp<NightVisionComponent>(uid))
                return;

            comp.GrantedNightVision = false;

            // Do not take over equipment, a trait, or another system's night vision.
            if (HasComp<NightVisionComponent>(uid))
                return;

            var nightVision = EnsureComp<NightVisionComponent>(uid);
            nightVision.IsEquipment = false;
            nightVision.Color = Color.FromHex("#808080");
            nightVision.IsActive = true;

            if (nightVision.ToggleAction != null)
            {
                if (nightVision.ToggleActionEntity != null)
                    _actions.RemoveAction(uid, nightVision.ToggleActionEntity);

                nightVision.ToggleAction = null;
                nightVision.ToggleActionEntity = null;
            }

            comp.GrantedNightVision = true;
            Dirty(uid, nightVision);
            return;
        }

        // Only revoke the night vision this system granted. Equipment, traits and
        // other effects (e.g. Umbrae or a Cortical Borer) must stay untouched.
        TryRevokeNightVision(uid, comp);
    }

    private void TryRevokeNightVision(EntityUid uid, ShadowkinComponent comp)
    {
        if (!comp.GrantedNightVision)
            return;

        // Keep ownership while another system still uses this night vision so we can revoke it later.
        if (HasExternalNightVision(uid))
            return;

        comp.GrantedNightVision = false;

        if (TryComp<NightVisionComponent>(uid, out var racialNightVision)
            && !racialNightVision.IsEquipment
            && racialNightVision.ToggleAction == null)
        {
            RemComp<NightVisionComponent>(uid);
        }
    }

    private bool HasExternalNightVision(EntityUid uid)
    {
        return HasComp<UmbraeComponent>(uid) || IsNightVisionUsedByBorer(uid);
    }

    private bool IsNightVisionUsedByBorer(EntityUid uid)
    {
        return TryComp<CorticalBorerInfestedComponent>(uid, out var infested)
            && (infested.AddedBorerNightVision || infested.PreviousHostNightVisionActive != null);
    }

    private void SetPassiveBuff(EntityUid uid, ShadowkinComponent comp, ShadowkinLightState state)
    {
        if (!TryComp<PassiveDamageComponent>(uid, out var passive))
            return;

        switch (state)
        {
            case ShadowkinLightState.Dark:
                passive.AllowedStates = new List<MobState>
                {
                    MobState.Alive,
                    MobState.Critical,
                };
                passive.Interval = 0.5f;
                passive.DamageCap = 0;
                break;

            case ShadowkinLightState.Low:
                passive.AllowedStates = new List<MobState> { MobState.Alive };
                passive.Interval = 1f;
                passive.DamageCap = comp.PassiveDamageCap;
                break;

            default:
                passive.AllowedStates = new List<MobState>();
                passive.Interval = 1f;
                passive.DamageCap = comp.PassiveDamageCap;
                break;
        }

        Dirty(uid, passive);
    }

    private void OnRefreshMovementSpeedModifiers(EntityUid uid, ShadowkinComponent comp,
        RefreshMovementSpeedModifiersEvent args)
    {
        if (comp.LightState is not (ShadowkinLightState.High or ShadowkinLightState.Extreme))
            return;

        if (!TryComp<MovementSpeedModifierComponent>(uid, out var movement))
            return;

        var sprintDifference = movement.BaseWalkSpeed / movement.BaseSprintSpeed;
        args.ModifySpeed(1f, sprintDifference);
    }

    private void ApplyLightDamage(EntityUid uid, float amount)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict.Add("Heat", amount);

        _damageable.TryChangeDamage(uid, damage, true, false);
    }
}
