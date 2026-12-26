// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Chat.UI;
using Content.Client.Gameplay;
using Content.Client.UserInterface.Controls;
using Content.Shared.Chat;
using Content.Shared.Chat.Prototypes;
using Content.Shared.Input;
using Content.Shared.Speech;
using Content.Shared.Whitelist;
using JetBrains.Annotations;
using Robust.Client.Player;
using Robust.Client.UserInterface.Controllers;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Input.Binding;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.UserInterface.Systems.Emotes;

[UsedImplicitly]
public sealed partial class EmotesUIController : UIController, IOnStateChanged<GameplayState>
{
    [Dependency] private readonly IPrototypeManager _prototypeManager = default!;
    [Dependency] private readonly IPlayerManager _playerManager = default!;

    private MenuButton? EmotesButton => UIManager.GetActiveUIWidgetOrNull<MenuBar.Widgets.GameTopMenuBar>()?.EmotesButton;
    private SimpleRadialMenu? _menu;

    private static readonly Dictionary<EmoteCategory, (string Tooltip, SpriteSpecifier Sprite)> EmoteGroupingInfo =
        new()
        {
            [EmoteCategory.General] = ("emote-menu-category-general", GeneralCategoryIcon), // Goob
            [EmoteCategory.Hands] = ("emote-menu-category-hands", HandsCategoryIcon), // Goob
            [EmoteCategory.Vocal] = ("emote-menu-category-vocal", VocalCategoryIcon), // Goob

            [EmoteCategory.Targeted] = ("pirate-emote-menu-targeted", // Pirate
                new SpriteSpecifier.Rsi(new ResPath("/Textures/Interface/Misc/pointing.rsi"), "pointing")),
            [EmoteCategory.Farts] = ("emote-menu-category-farts",
                new SpriteSpecifier.Texture(new ResPath("/Textures/_Goobstation/Interface/Emotes/fart.png"))), // Goobstation (obviously)
            [EmoteCategory.Face] = ("emote-menu-category-face", FaceCategoryIcon), // Goob
            [EmoteCategory.Body] = ("emote-menu-category-body", BodyCategoryIcon), // Goob
    };

    public void OnStateEntered(GameplayState state)
    {
        CommandBinds.Builder
            .Bind(ContentKeyFunctions.OpenEmotesMenu,
                new PointerInputCmdHandler(HandleEmoteKey, outsidePrediction: true))
            .Register<EmotesUIController>();
    }

    public void OnStateExited(GameplayState state)
    {
        CommandBinds.Unregister<EmotesUIController>();
    }

    internal void ToggleEmotesMenu(bool centered, EntityUid? target = null) // Pirate
    {
        if (_menu == null)
        {
            // setup window
            var prototypes = _prototypeManager.EnumeratePrototypes<EmotePrototype>();
            var models = ConvertToButtons(prototypes, GetEmoteTarget(target)); // Pirate

            _menu = new SimpleRadialMenu();
            _menu.SetButtons(models);
            SetupInteractions(centered); // Goob

            _menu.Open();

            _menu.OnClose += OnWindowClosed;
            _menu.OnOpen += OnWindowOpen;

            if (EmotesButton != null)
                EmotesButton.SetClickPressed(true);

            if (centered)
            {
                _menu.OpenCentered();
            }
            else
            {
                _menu.OpenOverMouseScreenPosition();
            }
        }
        else
        {
            _menu.OnClose -= OnWindowClosed;
            _menu.OnOpen -= OnWindowOpen;

            if (EmotesButton != null)
                EmotesButton.SetClickPressed(false);

            CloseMenu();
        }
    }

    public void UnloadButton()
    {
        if (EmotesButton == null)
            return;

        EmotesButton.OnPressed -= ActionButtonPressed;
    }

    public void LoadButton()
    {
        if (EmotesButton == null)
            return;

        EmotesButton.OnPressed += ActionButtonPressed;
    }

    private void ActionButtonPressed(BaseButton.ButtonEventArgs args)
    {
        ToggleEmotesMenu(true);
    }

    private void OnWindowClosed()
    {
        if (EmotesButton != null)
            EmotesButton.Pressed = false;

        CloseMenu();
    }

    private void OnWindowOpen()
    {
        if (EmotesButton != null)
            EmotesButton.Pressed = true;
    }

    private void CloseMenu()
    {
        if (_menu == null)
            return;

        ClearInteractions(); // Goob
        _menu.Dispose();
        _menu = null;
    }

    private IEnumerable<RadialMenuOptionBase> ConvertToButtons(IEnumerable<EmotePrototype> emotePrototypes, NetEntity? target) // Pirate
    {
        var whitelistSystem = EntitySystemManager.GetEntitySystem<EntityWhitelistSystem>();
        var player = _playerManager.LocalSession?.AttachedEntity;

        Dictionary<EmoteCategory, List<RadialMenuOptionBase>> emotesByCategory = new();
        foreach (var emote in emotePrototypes)
        {
            // Pirate: only offer targeted gestures when the wheel was opened over a real target.
            var targeted = emote.Category == EmoteCategory.Targeted;
            if (emote.Category == EmoteCategory.Invalid
                || (targeted ? target == null : emote.ChatTriggers.Count == 0)
                || !(player.HasValue && whitelistSystem.IsWhitelistPassOrNull(emote.Whitelist, player.Value))
                || whitelistSystem.IsWhitelistPass(emote.Blacklist, player.Value))
                continue;

            if (!emote.Available
                && EntityManager.TryGetComponent<SpeechComponent>(player.Value, out var speech)
                && !speech.AllowedEmotes.Contains(emote.ID))
                continue;

            if (!emotesByCategory.TryGetValue(emote.Category, out var list))
            {
                list = new List<RadialMenuOptionBase>();
                emotesByCategory.Add(emote.Category, list);
            }

            // Pirate: choose the pushup form before starting a routine.
            if (emote.ID == "RMCPushupRoutine")
            {
                list.Add(_Pirate.Pushup.RMCPushupRadialMenuSystem.Create(emote, EntityManager));
                continue;
            }

            // Pirate: capture the target before the mouse moves into the radial menu.
            var actionOption = new RadialMenuActionOption<(EmotePrototype, NetEntity?)>(
                HandleRadialButtonClick, (emote, targeted ? target : null))
            {
                IconSpecifier = RadialMenuIconSpecifier.With(emote.Icon),
                ToolTip = Loc.GetString(emote.Name)
            };
            list.Add(actionOption);
        }

        var models = new RadialMenuOptionBase[emotesByCategory.Count];
        var i = 0;
        foreach (var (key, list) in emotesByCategory)
        {
            var tuple = EmoteGroupingInfo[key];

            models[i] = new RadialMenuNestedLayerOption(list)
            {
                IconSpecifier = RadialMenuIconSpecifier.With(tuple.Sprite),
                ToolTip = Loc.GetString(tuple.Tooltip)
            };
            i++;
        }

        return models;
    }

    private void HandleRadialButtonClick((EmotePrototype Emote, NetEntity? Target) selection) // Pirate
    {
        EntityManager.RaisePredictiveEvent(new PlayEmoteMessage(selection.Emote.ID, selection.Target));
    }
}
