// SPDX-License-Identifier: AGPL-3.0-or-later
// Ported from ProjectOmu/OmuStation #2289 and #2301.

using System.Linq;
using System.Text.RegularExpressions;
using Content.Server.Popups;
using Content.Server.Power.EntitySystems;
using Content.Shared.Chat;
using Content.Shared.Dataset;
using Content.Shared.Random.Helpers;
using Content.Shared.StatusEffectNew;
using Content.Shared.Verbs;
using Content.Shared._Pirate.Arcade;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Pirate.Arcade;

public sealed class PolybiusSystem : EntitySystem
{
    private static readonly Regex GameName =
        new(@"(polybius|полібіус|полібіос)('s)?(\.*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly ProtoId<LocalizedDatasetPrototype> Whispers = "PolybiusWhispers";

    [Dependency] private readonly SharedAppearanceSystem _appearance = default!;
    [Dependency] private readonly PowerReceiverSystem _power = default!;
    [Dependency] private readonly PopupSystem _popup = default!;
    [Dependency] private readonly IPrototypeManager _prototype = default!;
    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly StatusEffectsSystem _statusEffects = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly SharedUserInterfaceSystem _ui = default!;

    public override void Initialize()
    {
        base.Initialize();

        SubscribeLocalEvent<PolybiusArcadeComponent, PolybiusArcadePlayMessage>(OnArcadePlay);
        SubscribeLocalEvent<PolybiusArcadeComponent, EntitySpokeEvent>(OnArcadeSpoke);
        SubscribeLocalEvent<PolybiusForgottenComponent, TransformSpeechEvent>(OnForgottenSpeech);
        SubscribeLocalEvent<PolybiusForgottenComponent, GetVerbsEvent<Verb>>(OnStopPlaying);
        SubscribeLocalEvent<PolybiusForgottenComponent, ComponentStartup>(OnStart);
    }

    public override void Update(float frameTime)
    {
        base.Update(frameTime);

        using var query = EntityQueryEnumerator<PolybiusArcadeComponent>();
        while (query.MoveNext(out var uid, out var arcade))
        {
            if (arcade.SpiralEndTime is not { } endTime || endTime > _timing.CurTime)
                continue;

            arcade.SpiralEndTime = null;
            _appearance.SetData(uid, PolybiusArcadeVisuals.Spiral, false);
        }

        var players = EntityQueryEnumerator<PolybiusForgottenComponent, ActorComponent>();
        while (players.MoveNext(out var player, out var forgotten, out _))
        {
            if (forgotten.NextWhisper > _timing.CurTime)
                continue;

            _popup.PopupEntity(_random.Pick(_prototype.Index(Whispers)), player, player);
            ScheduleWhisper(forgotten);
        }
    }

    private void OnStart(Entity<PolybiusForgottenComponent> ent, ref ComponentStartup args)
    {
        ScheduleWhisper(ent.Comp);
    }

    private void ScheduleWhisper(PolybiusForgottenComponent comp)
    {
        comp.NextWhisper = _timing.CurTime + TimeSpan.FromSeconds(_random.Next(45, 51));
    }

    private void OnStopPlaying(Entity<PolybiusForgottenComponent> ent, ref GetVerbsEvent<Verb> args)
    {
        if (args.User != ent.Owner)
            return;

        args.Verbs.Add(new Verb
        {
            Text = Loc.GetString("polybius-stop"),
            Act = () => _statusEffects.TryRemoveStatusEffect(ent.Owner, "StatusEffectPolybius"),
        });
    }

    private void OnForgottenSpeech(Entity<PolybiusForgottenComponent> ent, ref TransformSpeechEvent args)
    {
        if (!GameName.IsMatch(args.Message))
            return;

        args.Message = GameName.Replace(args.Message, match => FitReplacement(match, PickForgottenWord(ent.Comp)));
        _popup.PopupEntity(Loc.GetString(ent.Comp.Popup), ent, ent.Owner);
    }

    private string PickForgottenWord(PolybiusForgottenComponent forgotten)
    {
        var pool = _random.Prob(0.5f) ? forgotten.Names : forgotten.TrailOffs;
        var options = _prototype.Index(pool).Values.Where(word => word != forgotten.LastWord).ToList();
        forgotten.LastWord = _random.Pick(options);
        return Loc.GetString(forgotten.LastWord);
    }

    private static string FitReplacement(Match match, string replacement)
    {
        var name = match.Groups[1].Value;
        var text = replacement.EndsWith("...")
            ? replacement
            : replacement + match.Groups[2].Value + match.Groups[3].Value;

        if (name == name.ToUpperInvariant())
            return text.ToUpperInvariant();

        return match.Index == 0 ? char.ToUpperInvariant(text[0]) + text[1..] : text;
    }

    private void OnArcadePlay(Entity<PolybiusArcadeComponent> ent, ref PolybiusArcadePlayMessage args)
    {
        // Pirate makes the lingering effect opt-in and reversible from the player's own context menu.
        if (_power.IsPowered(ent.Owner)
            && _statusEffects.TrySetStatusEffectDuration(args.Actor, ent.Comp.StatusEffect, ent.Comp.Duration))
            _popup.PopupEntity(Loc.GetString(ent.Comp.PlayPopup), args.Actor, args.Actor);
        _ui.CloseUi(ent.Owner, args.UiKey, args.Actor);
    }

    private void OnArcadeSpoke(Entity<PolybiusArcadeComponent> ent, ref EntitySpokeEvent args)
    {
        ent.Comp.SpiralEndTime = _timing.CurTime + ent.Comp.SpiralDuration;
        _appearance.SetData(ent, PolybiusArcadeVisuals.Spiral, true);
    }
}
