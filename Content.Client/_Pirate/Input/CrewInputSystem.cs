// SPDX-FileCopyrightText: 2023-2026 RMC-14
// SPDX-License-Identifier: MIT

using Content.Client._EinsteinEngines.Language.Systems;
using Content.Client.Hands.Systems;
using Content.Client.Popups;
using Content.Shared._EinsteinEngines.Language.Systems;
using Content.Shared._Pirate.Input;
using Robust.Shared.Input.Binding;

namespace Content.Client._Pirate.Input;

// Based on RMC-14's other hand and language shortcuts (MIT).
public sealed class CrewInputSystem : EntitySystem
{
    [Dependency] private readonly HandsSystem _hands = default!;
    [Dependency] private readonly LanguageSystem _languages = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        CommandBinds.Builder
            .Bind(CrewKeyFunctions.InteractWithOtherHand, InputCmdHandler.FromDelegate(_ => InteractWithOtherHand()))
            .Bind(CrewKeyFunctions.CycleLanguage, InputCmdHandler.FromDelegate(_ => CycleLanguage()))
            .Register<CrewInputSystem>();
    }

    public override void Shutdown()
    {
        CommandBinds.Unregister<CrewInputSystem>();
        base.Shutdown();
    }

    private void InteractWithOtherHand()
    {
        if (!_hands.TryGetPlayerHands(out var hands) || hands.Value.Comp.ActiveHandId is not { } active)
            return;

        // Match the normal swap order even with more than two hands.
        var order = hands.Value.Comp.SortedHands;
        var index = order.IndexOf(active);
        if (index >= 0 && order.Count > 1)
            _hands.UIHandClick(hands.Value, order[(index + 1) % order.Count]);
    }

    private void CycleLanguage()
    {
        if (_languages.GetLocalSpeaker() is not { } speaker)
            return;

        var choices = new List<(string Id, string Name)>(speaker.SpokenLanguages.Count);
        foreach (var id in speaker.SpokenLanguages)
        {
            // Tau Ceti Basic has no chat prefix on Pirate, but we must be able to switch back to it.
            if (_languages.GetLanguagePrototype(id) is { } language &&
                (language.IsVisibleLanguage || id == SharedLanguageSystem.FallbackLanguagePrototype))
                choices.Add((language.ID, language.Name));
        }

        if (choices.Count == 0)
            return;

        choices.Sort(static (a, b) => StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name));
        var index = choices.FindIndex(choice => choice.Id == speaker.CurrentLanguage);
        var next = choices[(index + 1) % choices.Count];
        if (next.Id != speaker.CurrentLanguage)
            _languages.RequestSetLanguage(next.Id);

        _popup.PopupCursor(Loc.GetString("language-menu-current-language", ("language", next.Name)));
    }
}
