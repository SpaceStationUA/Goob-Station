using Content.Goobstation.Shared.Overlays;
using Content.Pirate.Shared.Vampire.Components;
using Content.Shared.Actions;
using Content.Shared.Alert;
using Content.Shared.Damage;
using Content.Shared.Damage.Components;
using Content.Shared.Damage.Systems;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Mobs;
using Content.Shared.Movement.Components;
using Content.Shared.Movement.Systems;
using Content.Shared.Shadowkin;
using Robust.Server.GameObjects;
using Robust.Shared.Containers;
using Robust.Shared.Map;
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

    private static readonly TimeSpan UpdateCooldown = TimeSpan.FromSeconds(1);
    private const float LightLookupRange = 20f;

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
    }

    private void OnShutdown(Entity<ShadowkinComponent> ent, ref ComponentShutdown args)
    {
        if (!IsLightSensitive(ent.Owner))
            return;

        _alerts.ClearAlert(ent.Owner, ent.Comp.LightAlert);

        if (TryComp<PassiveDamageComponent>(ent.Owner, out var passive))
        {
            passive.AllowedStates = new List<MobState> { MobState.Alive };
            passive.Interval = 1f;
            Dirty(ent.Owner, passive);
        }

        if (TryComp<NightVisionComponent>(ent.Owner, out var nightVision)
            && !nightVision.IsEquipment
            && nightVision.ToggleAction == null)
        {
            RemCompDeferred<NightVisionComponent>(ent.Owner);
        }
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var curTime = _timing.CurTime;
        var query = EntityQueryEnumerator<ShadowkinComponent>();
        while (query.MoveNext(out var uid, out var comp))
        {
            if (!IsLightSensitive(uid))
                continue;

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
        ToggleNightVision(ent.Owner, state);

        if (!ent.Comp.LightInitialized || stateChanged)
        {
            SetPassiveBuff(ent.Owner, state);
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

        // Shadegens make everything around them dark.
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

        var lights = _lookup.GetEntitiesInRange<PointLightComponent>(xform.Coordinates, LightLookupRange);
        foreach (var light in lights)
        {
            var lightComp = light.Comp;

            if (!lightComp.Enabled
                || lightComp.Radius < 1f
                || lightComp.Energy <= 0f
                || lightComp.ContainerOccluded)
                continue;

            var (lightPos, lightRot) = _transform.GetWorldPositionRotation(light.Owner);
            lightPos += lightRot.RotateVec(lightComp.Offset);

            var distance = (lightPos - worldPos).Length();
            if (distance > lightComp.Radius)
                continue;

            if (!_examine.InRangeUnOccluded(light.Owner, ent.Owner, lightComp.Radius))
                continue;

            var denom = distance / lightComp.Radius;
            var attenuation = 1f - denom * denom;
            if (attenuation <= 0f)
                continue;

            exposure += lightComp.Energy * attenuation * attenuation;

            if (exposure >= cap)
                return cap;
        }

        return exposure;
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

    private void ToggleNightVision(EntityUid uid, ShadowkinLightState state)
    {
        if (state == ShadowkinLightState.Dark)
        {
            // Do not take over equipment or a trait that already grants night vision.
            if (TryComp<NightVisionComponent>(uid, out var existing)
                && (existing.IsEquipment || existing.ToggleAction != null))
                return;

            var nightVision = existing ?? EnsureComp<NightVisionComponent>(uid);
            nightVision.IsEquipment = false;
            nightVision.Color = Color.FromHex("#808080");
            nightVision.IsActive = true;

            // This is a racial night vision, not an item toggle.
            // Remove its action so it cannot be used as a flashlight in bright rooms.
            if (nightVision.ToggleAction != null)
            {
                if (nightVision.ToggleActionEntity != null)
                    _actions.RemoveAction(uid, nightVision.ToggleActionEntity);

                nightVision.ToggleAction = null;
                nightVision.ToggleActionEntity = null;
            }

            Dirty(uid, nightVision);
            return;
        }

        // Only remove the night vision this system granted. Equipment and traits
        // (which keep their ToggleAction) must stay untouched.
        if (TryComp<NightVisionComponent>(uid, out var racialNightVision)
            && !racialNightVision.IsEquipment
            && racialNightVision.ToggleAction == null)
        {
            RemComp<NightVisionComponent>(uid);
        }
    }

    private void SetPassiveBuff(EntityUid uid, ShadowkinLightState state)
    {
        if (!TryComp<PassiveDamageComponent>(uid, out var passive))
            return;

        switch (state)
        {
            case ShadowkinLightState.Dark:
                // Starlight lets dark-adapted Shadekin regenerate even in crit.
                passive.AllowedStates = new List<MobState>
                {
                    MobState.Alive,
                    MobState.Critical,
                };
                passive.Interval = 0.5f;
                break;

            case ShadowkinLightState.Low:
                passive.AllowedStates = new List<MobState> { MobState.Alive };
                passive.Interval = 1f;
                break;

            default:
                // Annoying and brighter: passive regeneration is disabled.
                passive.AllowedStates = new List<MobState>();
                passive.Interval = 1f;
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

        // Heavy slowdown: sprint is brought down to walking speed.
        var sprintDifference = movement.BaseWalkSpeed / movement.BaseSprintSpeed;
        args.ModifySpeed(1f, sprintDifference);
    }

    private void ApplyLightDamage(EntityUid uid, float amount)
    {
        var damage = new DamageSpecifier();
        damage.DamageDict.Add("Heat", amount);

        // Starlight applies this directly, without the race's heat modifier.
        _damageable.TryChangeDamage(uid, damage, true, false);
    }
}
