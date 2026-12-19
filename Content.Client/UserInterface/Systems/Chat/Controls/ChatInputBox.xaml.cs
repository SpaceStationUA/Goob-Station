// SPDX-License-Identifier: MIT

using Content.Client.Stylesheets;
using Content.Shared.Chat;
using Content.Shared.Input;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing; // Goobstation - Voice chat

namespace Content.Client.UserInterface.Systems.Chat.Controls;

[Virtual]
public class ChatInputBox : PanelContainer
{
    public const string StyleClassChatPanel = "ChatPanel";
    public const string StyleClassChatLineEdit = "ChatLineEdit";
    public const string StyleClassChatFilterOptionButton = "ChatFilterOptionButton";

    public readonly ChannelSelectorButton ChannelSelector;
    public readonly HistoryLineEdit Input;
    public readonly ChannelFilterButton FilterButton;
    public readonly Button SearchButton; // Pirate: search the local chat history
    public readonly VoiceRadioButton VoiceRadio; // Goobstation - Voice chat
    protected readonly BoxContainer Container;
    internal readonly WrapContainer Rows; // Pirate
    protected ChatChannel ActiveChannel { get; private set; } = ChatChannel.Local;

    public ChatInputBox()
    {
        // Pirate: wrap the input and its buttons together when the channel names get long.
        Rows = new WrapContainer
        {
            LayoutAxis = Axis.Horizontal,
            SeparationOverride = 2,
            CrossSeparationOverride = 2
        };
        AddChild(Rows);
        Container = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            SeparationOverride = 2
        };
        Rows.AddChild(Container);

        ChannelSelector = new ChannelSelectorButton
        {
            Name = "ChannelSelector",
            ToggleMode = true,
            StyleClasses = { ChannelSelectorItemButton.StyleClassChatSelectorOptionButton },
            MinWidth = 75
        };
        Container.AddChild(ChannelSelector);
        VoiceRadio = new VoiceRadioButton // Goobstation - Voice chat
        {
            StyleClasses = { ChannelSelectorItemButton.StyleClassChatSelectorOptionButton },
        };
        Container.AddChild(VoiceRadio); // Goobstation - Voice chat
        if (IoCManager.Instance is { } ioc && ioc.TryResolveType<IChatVoiceControls>(out var voiceControls)) // Goobstation - Voice chat
        {
            foreach (var control in voiceControls.CreateControls()) // Goobstation - Voice chat
                Container.AddChild(control); // Goobstation - Voice chat
        }
        var messageRow = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Horizontal,
            HorizontalExpand = true,
            SeparationOverride = 2
        };
        Rows.AddChild(messageRow);
        Input = new HistoryLineEdit
        {
            Name = "Input",
            PlaceHolder = GetChatboxInfoPlaceholder(),
            HorizontalExpand = true,
            MinWidth = 150,
            MinHeight = 28,
            StyleClasses = { StyleClassChatLineEdit }
        };
        messageRow.AddChild(Input);
        // Pirate: keep the search field separate from outgoing messages and typing indicators.
        SearchButton = new Button
        {
            ToolTip = Loc.GetString("pirate-chat-search"),
            ToggleMode = true,
            SetWidth = 30,
            StyleClasses = { StyleClassChatFilterOptionButton }
        };
        SearchButton.AddChild(new TextureRect
        {
            TexturePath = "/Textures/Interface/VerbIcons/examine.svg.192dpi.png",
            CanShrink = true,
            Stretch = TextureRect.StretchMode.KeepAspectCentered,
            SetSize = new(22, 22),
            HorizontalAlignment = HAlignment.Center,
            VerticalAlignment = VAlignment.Center
        });
        messageRow.AddChild(SearchButton);
        FilterButton = new ChannelFilterButton
        {
            Name = "FilterButton",
            StyleClasses = { StyleClassChatFilterOptionButton }
        };
        messageRow.AddChild(FilterButton);
        AddStyleClass(StyleClassChatPanel);
        ChannelSelector.OnChannelSelect += UpdateActiveChannel;
    }

    protected override void FrameUpdate(FrameEventArgs args) // Goobstation - Voice chat
    {
        base.FrameUpdate(args);
        VoiceRadio.UpdateState();
    }

    private void UpdateActiveChannel(ChatSelectChannel selectedChannel)
    {
        ActiveChannel = (ChatChannel) selectedChannel;
    }

    private static string GetChatboxInfoPlaceholder()
    {
        return (BoundKeyHelper.IsBound(ContentKeyFunctions.FocusChat),
                BoundKeyHelper.IsBound(ContentKeyFunctions.CycleChatChannelForward)) switch
            {
                (true, true) => Loc.GetString("hud-chatbox-info",
                    ("talk-key", BoundKeyHelper.ShortKeyName(ContentKeyFunctions.FocusChat)),
                    ("cycle-key", BoundKeyHelper.ShortKeyName(ContentKeyFunctions.CycleChatChannelForward))),
                (true, false) => Loc.GetString("hud-chatbox-info-talk",
                    ("talk-key", BoundKeyHelper.ShortKeyName(ContentKeyFunctions.FocusChat))),
                (false, true) => Loc.GetString("hud-chatbox-info-cycle",
                    ("cycle-key", BoundKeyHelper.ShortKeyName(ContentKeyFunctions.CycleChatChannelForward))),
                (false, false) => Loc.GetString("hud-chatbox-info-unbound")
            };
    }
}
