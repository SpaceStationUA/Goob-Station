// SPDX-FileCopyrightText: 2026 Pirate
// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Numerics;
using Content.Client.UserInterface.Systems.Chat;
using Content.Client.UserInterface.Systems.Chat.Controls;
using Content.Shared._Starlight.CollectiveMind;
using Content.Shared.Chat;
using Content.Shared.Radio;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Prototypes;

namespace Content.Client._Pirate.Chat;

internal sealed class ChatInputRows : BoxContainer
{
    private const int Gap = 2;
    private readonly BoxContainer _controls;
    private readonly BoxContainer _message;
    private readonly ChannelSelectorButton _selector;
    private readonly VoiceRadioButton _voice;

    // A multiline label measures its longest line with the same font, padding and UI scale as the selector.
    private readonly Button _names = new()
    {
        Visible = false,
        ReservesSpace = true,
        StyleClasses = { ChannelSelectorItemButton.StyleClassChatSelectorOptionButton },
    };

    public ChatInputRows(BoxContainer controls, BoxContainer message, ChannelSelectorButton selector, VoiceRadioButton voice)
    {
        SeparationOverride = Gap;
        _controls = controls;
        _message = message;
        _selector = selector;
        _voice = voice;
        AddChild(controls);
        AddChild(message);
        AddChild(_names);

        selector.Popup.ChannelsChanged += UpdateNames;
        voice.Popup.TalkChannelsChanged += InvalidateMeasure;
        UpdateNames(UserInterfaceManager.GetUIController<ChatUIController>().SelectableChannels);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _selector.Popup.ChannelsChanged -= UpdateNames;
            _voice.Popup.TalkChannelsChanged -= InvalidateMeasure;
        }

        base.Dispose(disposing);
    }

    private void UpdateNames(ChatSelectChannel channels)
    {
        _names.Text = string.Join('\n', ChannelNames(channels));
        InvalidateMeasure();
    }

    private static IEnumerable<string> ChannelNames(ChatSelectChannel channels)
    {
        foreach (var channel in Enum.GetValues<ChatSelectChannel>())
        {
            if ((channel & channels) != 0 && Loc.TryGetString($"hud-chatbox-select-channel-{channel}", out var name))
                yield return name;
        }

        // A typed prefix previews the channel even without the corresponding headset key.
        var prototypes = IoCManager.Resolve<IPrototypeManager>();
        if ((channels & ChatSelectChannel.Radio) != 0)
        {
            foreach (var radio in prototypes.EnumeratePrototypes<RadioChannelPrototype>())
            {
                if (radio.KeyCode != '\0' && Loc.TryGetString(radio.Name, out var name))
                    yield return name;
            }
        }

        if ((channels & ChatSelectChannel.CollectiveMind) != 0)
        {
            foreach (var mind in prototypes.EnumeratePrototypes<CollectiveMindPrototype>())
            {
                if (mind.KeyCode != '\0' && Loc.TryGetString(mind.Name, out var name))
                    yield return name;
            }
        }
    }

    protected override Vector2 MeasureOverride(Vector2 availableSize)
    {
        _controls.Measure(availableSize);
        _message.Measure(availableSize);
        _names.Measure(availableSize);

        // Only the wrap decision needs the maximum. Give unused button space back to the draft.
        var width = _controls.DesiredSize.X + Gap + _message.DesiredSize.X;
        width += MathF.Max(0, _names.DesiredSize.X - _selector.DesiredSize.X);
        if (_voice.Visible)
            width += MathF.Max(0, _voice.Popup.MeasureTalkWidth() - _voice.DesiredSize.X);

        Orientation = width > availableSize.X ? LayoutOrientation.Vertical : LayoutOrientation.Horizontal;
        return base.MeasureOverride(availableSize);
    }
}
