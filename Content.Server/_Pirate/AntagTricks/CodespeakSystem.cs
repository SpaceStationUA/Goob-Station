// SPDX-License-Identifier: AGPL-3.0-or-later
using Content.Server._EinsteinEngines.Language;
using Content.Server.Popups;
using Content.Shared._EinsteinEngines.Language.Components;
using Content.Shared.Eye.Blinding.Components;
using Content.Shared.Hands.EntitySystems;
using Content.Shared.Interaction.Events;

namespace Content.Server._Pirate.AntagTricks;

[RegisterComponent]
public sealed partial class CodespeakManualComponent : Component;

/// <summary>Trauma's reusable manual teaches a native Pirate language, including to anyone who confiscates it.</summary>
public sealed class CodespeakSystem : EntitySystem
{
    [Dependency] private readonly LanguageSystem _languages = default!;
    [Dependency] private readonly SharedHandsSystem _hands = default!;
    [Dependency] private readonly PopupSystem _popup = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<CodespeakManualComponent, UseInHandEvent>(OnRead);
    }

    private void OnRead(Entity<CodespeakManualComponent> manual, ref UseInHandEvent args)
    {
        var user = args.User;
        if (args.Handled || !_hands.IsHolding(user, manual) || !HasComp<LanguageSpeakerComponent>(user))
            return;

        args.Handled = true;
        if (TryComp<BlindableComponent>(user, out var eyes) && eyes.IsBlind)
        {
            _popup.PopupEntity(Loc.GetString("pirate-codespeak-blind"), manual, user);
            return;
        }

        _languages.AddLanguage(user, "Codespeak");
        _popup.PopupEntity(Loc.GetString("pirate-codespeak-learnt"), manual, user);
    }
}
