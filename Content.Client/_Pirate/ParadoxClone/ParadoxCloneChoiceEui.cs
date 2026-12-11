// SPDX-License-Identifier: AGPL-3.0-or-later

using System.Linq;
using System.Numerics;
using Content.Client.Eui;
using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.ParadoxClone;
using Content.Shared.Eui;
using Robust.Client.UserInterface.Controls;

namespace Content.Client._Pirate.ParadoxClone;

public sealed class ParadoxCloneChoiceEui : BaseEui
{
    private sealed record Original(int Index, string Name) : ListData;

    private readonly FancyWindow _window = new() { Title = Loc.GetString("paradox-clone-choice-title") };
    private readonly BoxContainer _body = new()
    {
        Orientation = BoxContainer.LayoutOrientation.Vertical,
        SeparationOverride = 10,
        Margin = new Thickness(12),
    };

    public ParadoxCloneChoiceEui()
    {
        _window.XamlChildren.Add(_body);
        _window.OnClose += OnClose;
    }

    public override void HandleState(EuiStateBase state)
    {
        if (state is not ParadoxCloneChoiceState choice)
            return;

        _body.RemoveAllChildren();
        if (choice.Names == null)
        {
            AddSide(false, "paradox-clone-choice-friendly", "paradox-clone-choice-friendly-hint");
            AddSide(true, "paradox-clone-choice-hostile", "paradox-clone-choice-hostile-hint");
        }
        else
        {
            _window.SetSize = new Vector2(435, 460);
            _body.AddChild(new Label
            {
                Text = Loc.GetString(choice.Revision > 1 ? "paradox-clone-choice-refresh" : "paradox-clone-choice-original"),
            });
            var search = new LineEdit { PlaceHolder = Loc.GetString("paradox-clone-choice-search") };
            _body.AddChild(search);
            var list = new SearchListContainer
            {
                SearchBar = search,
                DataFilterCondition = (text, data) => ((Original) data).Name.Contains(text, StringComparison.OrdinalIgnoreCase),
                GenerateItem = (data, button) =>
                {
                    button.StyleBoxOverride = null;
                    button.AddChild(new Label { Text = ((Original) data).Name, ClipText = true });
                },
                ItemPressed = (_, data) => SendMessage(new ChooseParadoxOriginal(((Original) data).Index, choice.Revision)),
            };
            _body.AddChild(list);
            list.PopulateList(choice.Names.Select((name, i) => new Original(i, name)).ToList());
        }

        _body.AddChild(new Label { Text = Loc.GetString("paradox-clone-choice-timeout"), Modulate = Color.LightGray });
        _window.OpenCentered();
    }

    private void AddSide(bool hostile, string title, string description)
    {
        var button = new Button { Text = Loc.GetString(title), HorizontalExpand = true };
        button.OnPressed += _ => SendMessage(new ChooseParadoxSide(hostile));
        _body.AddChild(button);
        _body.AddChild(new RichTextLabel { Text = Loc.GetString(description), SetWidth = 390 });
    }

    private void OnClose() => SendMessage(new CloseEuiMessage());

    public override void Closed()
    {
        _window.OnClose -= OnClose;
        _window.Close();
    }
}
