using Content.Client.Message;
using Content.Client.Stylesheets;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Psionics.Glimmer;
using Robust.Client.UserInterface;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Timing;

namespace Content.Client.Psionics.Glimmer;

public sealed class DisturbanceDetectorStatusControl : Control
{
    private readonly Entity<DisturbanceDetectorComponent> _entity;
    private readonly ItemToggleSystem _toggle;
    private readonly RichTextLabel _label;
    private string _lastText = string.Empty;

    public DisturbanceDetectorStatusControl(Entity<DisturbanceDetectorComponent> entity, ItemToggleSystem toggle)
    {
        _entity = entity;
        _toggle = toggle;
        _label = new RichTextLabel { StyleClasses = { StyleClass.ItemStatus } };
        AddChild(_label);
        UpdateLabel();
    }

    protected override void FrameUpdate(FrameEventArgs args)
    {
        base.FrameUpdate(args);
        UpdateLabel();
    }

    private void UpdateLabel()
    {
        var text = _toggle.IsActivated(_entity.Owner)
            ? Loc.GetString("disturbance-detector-reading", ("level", FormatLevel(_entity.Comp.Reading)))
            : Loc.GetString("disturbance-detector-off");

        if (text == _lastText)
            return;

        _lastText = text;
        _label.SetMarkup(text);
    }

    private static string FormatLevel(float level)
    {
        var rounded = (int) MathF.Round(level);
        return rounded > 0 ? $"+{rounded}" : rounded.ToString();
    }
}
