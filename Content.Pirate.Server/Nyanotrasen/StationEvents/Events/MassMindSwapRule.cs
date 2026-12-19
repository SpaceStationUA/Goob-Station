using Content.Server.Chat.Systems;
using Content.Server.Psionics.Glimmer;
using Content.Server.StationEvents.Components;
using Content.Server.StationEvents.Events;
using Content.Shared._DV.Psionics.Components;
using Content.Shared._DV.Psionics.Systems;
using Content.Shared._DV.Psionics.Systems.PsionicPowers;
using Content.Shared.GameTicking.Components;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Robust.Server.Audio;
using Robust.Shared.Audio;
using Robust.Shared.Player;
using Robust.Shared.Random;

namespace Content.Server.Nyanotrasen.StationEvents.Events;

/// <summary>
/// Forces a mind swap on multiple pairs of non-insulated potential psionic entities.
/// </summary>
internal sealed class MassMindSwapRule : StationEventSystem<MassMindSwapRuleComponent>
{
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly AudioSystem _audio = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly SharedMindSwapPowerSystem _mindSwap = default!;
    [Dependency] private readonly MobStateSystem _mobStateSystem = default!;
    [Dependency] private readonly SharedPsionicSystem _psionic = default!;
    [Dependency] private readonly GlimmerDisturbanceSystem _disturbance = default!;

    private TimeSpan _warningSoundLength;
    private ResolvedSoundSpecifier _resolvedWarningSound = String.Empty;
    protected override void Started(EntityUid uid, MassMindSwapRuleComponent component, GameRuleComponent gameRule, GameRuleStartedEvent args)
    {
        base.Started(uid, component, gameRule, args);

        _resolvedWarningSound = _audio.ResolveSound(component.SwapWarningSound);
        _warningSoundLength = _audio.GetAudioLength(_resolvedWarningSound);

        component.SwapTime = Timing.CurTime + component.Delay;
        component.SoundTime = component.SwapTime - _warningSoundLength;

        var announcement = Loc.GetString("mass-mind-swap-event-announcement", ("time", component.Delay.TotalSeconds));
        var sender = Loc.GetString("mass-mind-swap-event-sender");
        _chat.DispatchGlobalAnnouncement(announcement, sender, true, component.AnnouncementSound, Color.White);
    }

    protected override void Ended(EntityUid uid, MassMindSwapRuleComponent component, GameRuleComponent gameRule, GameRuleEndedEvent args)
    {
        // Ended rules remain on the map, including when an admin cancels the countdown.
        component.SoundTime = null;
        component.SwapTime = null;
        base.Ended(uid, component, gameRule, args);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        var query = EntityQueryEnumerator<MassMindSwapRuleComponent, GameRuleComponent>();
        while (query.MoveNext(out var uid, out var comp, out var ruleComp))
        {
            if (comp.SoundTime != null && comp.SoundTime <= Timing.CurTime)
            {
                _audio.PlayGlobal(_resolvedWarningSound, Filter.Broadcast(), true);
                comp.SoundTime = null;
            }

            if (comp.SwapTime == null || comp.SwapTime > Timing.CurTime)
                continue;

            SwapMinds(uid, comp);
            comp.SwapTime = null;
            GameTicker.EndGameRule(uid, ruleComp);
        }
    }

    private void SwapMinds(EntityUid uid, MassMindSwapRuleComponent component)
    {
        List<EntityUid> psionicActors = new();

        var query = EntityQueryEnumerator<PotentialPsionicComponent, MobStateComponent>();
        while (query.MoveNext(out var psion, out _, out var mobState))
        {
            if (!_mobStateSystem.IsAlive(psion, mobState) || !_psionic.CanBeTargeted(psion))
                continue;

            // Only swap between connected players — no mindswapping NPCs
            if (HasComp<ActorComponent>(psion))
                psionicActors.Add(psion);
        }

        var maxPairs = Math.Min(component.MaxNumberOfPairs, psionicActors.Count / 2);
        if (maxPairs <= 0)
            return;

        var swapPairCount = _random.Next(1, maxPairs + 1);

        for (; swapPairCount > 0 && psionicActors.Count > 1; swapPairCount--)
        {
            var target01 = _random.PickAndTake(psionicActors);
            var target02 = _random.PickAndTake(psionicActors);

            // Do the swap. Also ignore mindshields, because this is the big boi swap.
            if (!_mindSwap.SwapMinds(target01, target02, false, component.IsTemporary, true))
                continue;

            _disturbance.RegisterAffected(uid, target01);
            _disturbance.RegisterAffected(uid, target02);
        }
    }
}
