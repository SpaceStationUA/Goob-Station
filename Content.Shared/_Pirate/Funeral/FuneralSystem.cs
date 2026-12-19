// SPDX-License-Identifier: AGPL-3.0-or-later
// Trauma Station 855662c6. Pirate uses its existing Bible and body-part systems.

using Content.Goobstation.Common.Religion;
using Content.Goobstation.Shared.Bible;
using Content.Shared.Body.Components;
using Content.Shared.Body.Part;
using Content.Shared.Body.Systems;
using Content.Shared.Chemistry.EntitySystems;
using Content.Shared.Examine;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Mind.Components;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Systems;
using Content.Shared.Popups;
using Robust.Shared.Audio;
using Robust.Shared.Audio.Systems;
using Robust.Shared.Network;

namespace Content.Shared._Pirate.Funeral;

public sealed class FuneralSystem : EntitySystem
{
    [Dependency] private readonly SharedBodySystem _body = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;
    [Dependency] private readonly SharedAudioSystem _audio = default!;
    [Dependency] private readonly SharedPopupSystem _popup = default!;
    [Dependency] private readonly SharedSolutionContainerSystem _solutions = default!;
    [Dependency] private readonly INetManager _net = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BodyComponent, MindAddedMessage>(OnMindAdded);
        SubscribeLocalEvent<BibleComponent, BeforeRangedInteractEvent>(OnConsecrate);
        SubscribeLocalEvent<FuneralHolyComponent, ExaminedEvent>(OnExamined);
        SubscribeLocalEvent<FuneralHolyComponent, MobStateChangedEvent>(OnStateChanged);
        SubscribeLocalEvent<FuneralHolyComponent, CremationOutputEvent>(OnCremated);
    }

    private void OnMindAdded(Entity<BodyComponent> ent, ref MindAddedMessage args)
    {
        if (_net.IsClient || !HasComp<HumanoidAppearanceComponent>(ent))
            return;

        // Pirate has no HadMind flag. Remember only bodies actually occupied by a player.
        if (args.Mind.Comp.UserId != null)
            EnsureComp<FuneralHistoryComponent>(ent);

        RemComp<FuneralHolyComponent>(ent);
    }

    private void OnStateChanged(Entity<FuneralHolyComponent> ent, ref MobStateChangedEvent args)
    {
        if (_net.IsServer && args.NewMobState != MobState.Dead)
            RemCompDeferred<FuneralHolyComponent>(ent);
    }

    private void OnConsecrate(Entity<BibleComponent> ent, ref BeforeRangedInteractEvent args)
    {
        if (_net.IsClient || args.Handled || !args.CanReach || args.Target is not { } target ||
            args.User == target || !HasComp<BibleUserComponent>(args.User) ||
            !HasComp<HumanoidAppearanceComponent>(target) || !_mobState.IsDead(target))
            return;

        args.Handled = true;
        var failure = GetFailure(target);
        if (failure != null)
        {
            _popup.PopupEntity(Loc.GetString(failure), target, args.User, PopupType.SmallCaution);
            return;
        }

        EnsureComp<FuneralHolyComponent>(target);
        Spawn("EffectSpark", Transform(target).Coordinates);
        _audio.PlayPvs(new SoundPathSpecifier("/Audio/Effects/holy.ogg", AudioParams.Default.WithVolume(-4f)), target);
        _popup.PopupEntity(Loc.GetString("funeral-complete"), target, args.User);
    }

    private string? GetFailure(EntityUid target)
    {
        if (HasComp<FuneralHolyComponent>(target))
            return "funeral-already";

        if (!_body.BodyHasPartType(target, BodyPartType.Head))
            return "funeral-no-head";

        if (!HasComp<FuneralHistoryComponent>(target) || !TryComp<MindContainerComponent>(target, out var mind))
            return "funeral-no-history";

        // A disconnected player or a ghost visiting the body can still return.
        if (mind.HasMind)
            return "funeral-soul-present";

        if (!TryComp<BloodstreamComponent>(target, out var blood) ||
            !_solutions.TryGetSolution(target, blood.BloodSolutionName, out _, out var solution) ||
            solution.GetTotalPrototypeQuantity("Formaldehyde") <= 10)
            return "funeral-needs-embalming";

        return null;
    }

    private void OnExamined(Entity<FuneralHolyComponent> ent, ref ExaminedEvent args)
        => args.PushMarkup(Loc.GetString("funeral-examined"));

    private void OnCremated(Entity<FuneralHolyComponent> ent, ref CremationOutputEvent args)
    {
        // Recheck at the end of the cremation in case a player has returned.
        if (_mobState.IsDead(ent) && TryComp<MindContainerComponent>(ent.Owner, out var mind) && !mind.HasMind)
            args.OutputPrototype = "HolyAsh";
    }
}
