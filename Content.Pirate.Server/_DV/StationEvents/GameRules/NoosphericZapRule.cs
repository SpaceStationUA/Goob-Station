using Content.Server._DV.Psionics.Systems;
using Content.Server._DV.StationEvents.Components;
using Content.Server.Popups;
using Content.Server.Psionics.Glimmer;
using Content.Server.StationEvents.Events;
using Content.Shared._DV.Psionics.Components;
using Content.Shared.GameTicking.Components;
using Content.Shared.Jittering;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Content.Shared.Speech.EntitySystems;
using Content.Shared.Stunnable;
using Robust.Shared.Player;

namespace Content.Server._DV.StationEvents.GameRules;

/// <summary>
/// Zaps everyone, rolling psionics and disorienting them
/// </summary>
internal sealed class NoosphericZapRule : StationEventSystem<NoosphericZapRuleComponent>
{
    [Dependency] private readonly SharedJitteringSystem _jittering = default!;
    [Dependency] private readonly MobStateSystem _mobStateSystem = default!;
    [Dependency] private readonly PopupSystem _popupSystem = default!;
    [Dependency] private readonly PsionicSystem _psionic = default!;
    [Dependency] private readonly SharedStunSystem _stun = default!;
    [Dependency] private readonly SharedStutteringSystem _stuttering = default!;
    [Dependency] private readonly GlimmerDisturbanceSystem _disturbance = default!;

    protected override void Started(EntityUid uid, NoosphericZapRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        var query = EntityQueryEnumerator<PotentialPsionicComponent, MobStateComponent>();

        while (query.MoveNext(out var potPsion, out var potPsionComponent, out var mobStateComponent))
        {
            if (!_mobStateSystem.IsAlive(potPsion, mobStateComponent))
                continue;

            if (!HasComp<ActorComponent>(potPsion)) // Skip non-player entities.
                continue;

            if (!_psionic.CanBeTargeted(potPsion))
                continue;

            // Zap psionics and re-open spent drug rolls. Potential-only entities are never
            // zapped - they can only become psionic via crystals, jobs, species, traits
            // or a random roundstart roll, and drugs don't work without the Psionic component.
            if (potPsionComponent.Rolled || HasComp<PsionicComponent>(potPsion))
            {
                Zap(potPsion, potPsionComponent);
                _disturbance.RegisterAffected(uid, potPsion);
            }
        }
    }

    private void Zap(EntityUid psionic, PotentialPsionicComponent potPsionComp)
    {
        _stun.TryUpdateParalyzeDuration(psionic, TimeSpan.FromSeconds(5));
        _jittering.DoJitter(psionic, TimeSpan.FromSeconds(5), false);
        _stuttering.DoStutter(psionic, TimeSpan.FromSeconds(15), false);

        var grantedRoll = _psionic.GrantPsionicRoll((psionic, potPsionComp));
        var message = grantedRoll
            ? "gamerule-noospheric-zap-seize-potential-regained"
            : "gamerule-noospheric-zap-seize";

        _popupSystem.PopupEntity(Loc.GetString(message), psionic, psionic, PopupType.LargeCaution);
    }
}
