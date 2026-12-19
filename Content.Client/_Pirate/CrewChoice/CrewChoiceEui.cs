// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Client.Eui;
using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.CrewChoice;
using Content.Shared.Eui;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client._Pirate.CrewChoice;

public sealed class CrewChoiceEui : BaseEui
{
    private readonly FancyWindow _window = new();

    public CrewChoiceEui()
    {
        _window.OnClose += OnClose;
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not CrewChoiceState choice)
            return;

        _window.Title = choice.Title;
        var body = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            Margin = new Thickness(12),
            SeparationOverride = 6,
        };
        body.AddChild(new RichTextLabel { Text = choice.Description, SetWidth = 420 });
        var options = new BoxContainer
        {
            Orientation = BoxContainer.LayoutOrientation.Vertical,
            SeparationOverride = 4,
        };
        if (choice.Choices.Length > 6)
        {
            var scroll = new ScrollContainer { SetHeight = 270, SetWidth = 440, HScrollEnabled = false };
            scroll.AddChild(options);
            body.AddChild(scroll);
        }
        else
            body.AddChild(options);

        for (var i = 0; i < choice.Choices.Length; i++)
        {
            var index = i;
            var button = new Button { Text = choice.Choices[i], HorizontalExpand = true };
            button.OnPressed += _ => SendMessage(new SelectCrewChoice(index));
            options.AddChild(button);
        }

        body.AddChild(new Countdown(choice.Deadline) { Modulate = Color.LightGray });
        var dismiss = new Button { Text = Loc.GetString("pirate-choice-dismiss") };
        dismiss.OnPressed += _ => _window.Close();
        body.AddChild(dismiss);
        _window.XamlChildren.Add(body);
        _window.OpenCentered();
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.Close();
    }

    private sealed class Countdown(TimeSpan deadline) : Label
    {
        private readonly IGameTiming _timing = IoCManager.Resolve<IGameTiming>();
        private int _seconds = -1;

        protected override void FrameUpdate(FrameEventArgs args)
        {
            base.FrameUpdate(args);
            var seconds = Math.Max(0, (int) Math.Ceiling((deadline - _timing.CurTime).TotalSeconds));
            if (_seconds == seconds)
                return;

            _seconds = seconds;
            Text = Loc.GetString("pirate-choice-remaining", ("seconds", seconds));
        }
    }
}
