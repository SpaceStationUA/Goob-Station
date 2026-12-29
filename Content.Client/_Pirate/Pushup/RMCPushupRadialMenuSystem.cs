// SPDX-FileCopyrightText: 2023-2026 RMC-14
// SPDX-License-Identifier: MIT

using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.Pushup;
using Content.Shared.Chat.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client._Pirate.Pushup;

public sealed class RMCPushupRadialMenuSystem : EntitySystem
{
    private static readonly ResPath Icon = new("_Pirate/Actions/pushups.rsi");
    private SimpleRadialMenu? _menu;

    public override void Initialize()
    {
        SubscribeNetworkEvent<RMCPushupMenuEvent>(OnOpen);
    }

    public override void Shutdown()
    {
        _menu?.Close();
        base.Shutdown();
    }

    // Pirate: use the same two choices for the chat trigger and the routine key.
    private void OnOpen(RMCPushupMenuEvent args)
    {
        _menu?.Close();
        _menu = new SimpleRadialMenu();
        _menu.SetButtons(Choices(EntityManager));
        _menu.OnClose += () => _menu = null;
        _menu.OpenCentered();
    }

    public static RadialMenuOptionBase Create(EmotePrototype emote, IEntityManager entities) =>
        new RadialMenuNestedLayerOption(Choices(entities))
        {
            IconSpecifier = RadialMenuIconSpecifier.With(emote.Icon),
            ToolTip = Robust.Shared.Localization.Loc.GetString(emote.Name),
        };

    private static RadialMenuOptionBase[] Choices(IEntityManager entities) =>
    [
        Form(RMCPushupForm.Proper, "rmc-pushup-form-proper", "proper", entities),
        Form(RMCPushupForm.Knees, "rmc-pushup-form-knees", "knees", entities),
    ];

    private static RadialMenuOptionBase Form(RMCPushupForm form, string tooltip, string state, IEntityManager entities) =>
        new RadialMenuActionOption<RMCPushupForm>(
            selected => entities.RaisePredictiveEvent(new RMCPushupSelectedEvent(selected)), form)
        {
            IconSpecifier = RadialMenuIconSpecifier.With(new SpriteSpecifier.Rsi(Icon, state)),
            ToolTip = Robust.Shared.Localization.Loc.GetString(tooltip),
        };
}
