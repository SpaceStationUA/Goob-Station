using Content.Goobstation.Common.Body.Components;
using Content.Goobstation.Common.Grab;
using Content.Goobstation.Common.MartialArts;
using Content.Goobstation.Shared.Body;
using Content.Goobstation.Shared.GrabIntent;
using Content.Goobstation.Shared.Medical.Heart;
using Content.Server.Body.Components;
using Content.Shared._DV.CosmicCult.Components;
using Content.Shared._Shitmed.Body.Components;
using Content.Shared._Shitmed.Medical.Surgery.Consciousness;
using Content.Shared.Body.Components;
using Content.Shared.Mobs.Components;

namespace Content.Server.Body.Systems;

public sealed partial class RespiratorSystem
{
    private EntityQuery<BreathingImmunityComponent> _breathingImmunityQuery;
    private EntityQuery<SpecialBreathingImmunityComponent> _specialBreathingImmunityQuery;
    private EntityQuery<CosmicCultComponent> _cosmicCultQuery;
    private EntityQuery<GrabbableComponent> _grabbableQuery;
    private EntityQuery<KravMagaBlockedBreathingComponent> _kravMagaQuery;

    private void InitializeGoobQueries()
    {
        _breathingImmunityQuery = GetEntityQuery<BreathingImmunityComponent>();
        _specialBreathingImmunityQuery = GetEntityQuery<SpecialBreathingImmunityComponent>();
        _cosmicCultQuery = GetEntityQuery<CosmicCultComponent>();
        _grabbableQuery = GetEntityQuery<GrabbableComponent>();
        _kravMagaQuery = GetEntityQuery<KravMagaBlockedBreathingComponent>();
    }

    private bool GoobHasBreathingImmunity(EntityUid uid)
        => _breathingImmunityQuery.HasComp(uid) || _specialBreathingImmunityQuery.HasComp(uid);

    // Can breathe check for grab or if they need air
    private bool GoobCanBreathe(EntityUid uid, RespiratorComponent respirator, MobStateComponent? mobState = null)
    {
        if (GoobHasBreathingImmunity(uid))
            return true;

        // DeltaV: Cosmic Cult - One line change but a refactor would be better. this is kinda cringe.
        // Makes cultists gasp and respirate but not asphyxiate in space.
        if (_cosmicCultQuery.TryComp(uid, out var cultComponent)
            && !cultComponent.Respiration
            && !_mobState.IsIncapacitated(uid, mobState))
            return true;

        var airEv = new CheckNeedsAirEvent();
        RaiseLocalEvent(uid, ref airEv);

        if (airEv.Cancelled || HasComp<LifeSupportedComponent>(uid))
            return true;

        if (TryComp<CardiacArrestComponent>(uid, out var arrest) && _gameTiming.CurTime >= arrest.SustainedUntil)
            return false;

        var breathEv = new BreathAttemptEvent();
        RaiseLocalEvent(uid, ref breathEv);

        if (breathEv.Cancelled)
            return false;

        if (respirator.Saturation < respirator.SuffocationThreshold)
            return false;
        if (_grabbableQuery.TryComp(uid, out var grabbable)
            && grabbable.GrabStage == GrabStage.Suffocate)
            return false;

        return !_kravMagaQuery.HasComp(uid);
    }

    private float ShitmedGetSaturationLossMultiplier(Entity<RespiratorComponent> ent)
    {
        var organs = _bodySystem.GetBodyOrganEntityComps<LungComponent>(ent.Owner);
        var multiplier = -1f;
        foreach (var (_, lung, _) in organs)
        {
            multiplier *= lung.SaturationLoss * ent.Comp.SaturationLoss; // Goob Edit - In a DeltaV Edit :o
        }
        return multiplier;
    }

    private void ShitmedTakeSuffocationConsciousnessModifier(Entity<RespiratorComponent> ent)
    {
        if (_consciousness.TryGetNerveSystem(ent, out var nerveSys))
        {
            if (!_consciousness.TryGetConsciousnessModifier(ent, nerveSys.Value, out var modifier, "Suffocation"))
            {
                _consciousness.AddConsciousnessModifier(
                    ent,
                    nerveSys.Value,
                    -ent.Comp.Damage.GetTotal(),
                    identifier: "Suffocation",
                    type: ConsciousnessModType.Pain);
            }
            else
            {
                _consciousness.SetConsciousnessModifier(
                    ent,
                    nerveSys.Value,
                    modifier.Value.Change - ent.Comp.Damage.GetTotal(),
                    identifier: "Suffocation",
                    type: ConsciousnessModType.Pain);
            }
        }
    }

    private void ShitmedStopSuffocationConsciousnessModifier(Entity<BodyComponent> ent)
    {
        if (!TryComp(ent, out RespiratorComponent? respirator))
            return;

        if (_consciousness.TryGetNerveSystem(ent, out var nerveSys)
            && _consciousness.TryGetConsciousnessModifier(ent, nerveSys.Value, out var modifier, "Suffocation"))
        {
            if (modifier.Value.Change < respirator.DamageRecovery.GetTotal())
            {
                _consciousness.RemoveConsciousnessModifier(ent, nerveSys.Value, "Suffocation");
            }
            else
            {
                _consciousness.SetConsciousnessModifier(
                    ent,
                    nerveSys.Value,
                    modifier.Value.Change + respirator.DamageRecovery.GetTotal(),
                    identifier: "Suffocation",
                    type: ConsciousnessModType.Pain);
            }
        }
    }
}