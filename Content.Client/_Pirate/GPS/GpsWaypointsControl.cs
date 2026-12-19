// SPDX-FileCopyrightText: Adventure Time SS14 contributors
// SPDX-License-Identifier: AGPL-3.0-only

using Content.Client.UserInterface.Controls;
using Content.Shared._Pirate.GPS;
using Robust.Client.Graphics;
using Robust.Client.UserInterface.Controls;
using Robust.Shared.Map;

namespace Content.Client._Pirate.GPS;

/// <summary>Adventure Time waypoint rows using Pirate's existing direction icon and GPS compass orientation.</summary>
public sealed class GpsWaypointsControl : BoxContainer
{
    [Dependency] private readonly IEyeManager _eye = default!;
    private readonly LineEdit _name = new()
    {
        HorizontalExpand = true,
        PlaceHolder = Loc.GetString("pirate-gps-waypoint-name"),
        IsValid = value => value.Length <= GpsWaypointsMessage.MaxNameLength,
    };
    private readonly Button _save = new() { Text = Loc.GetString("pirate-gps-waypoint-save") };
    private readonly BoxContainer _rows = new() { Orientation = LayoutOrientation.Vertical };
    private readonly List<(MapCoordinates Point, DirectionIcon Arrow, Label Range)> _indicators = new();
    private float _refreshIn;
    private MapCoordinates? _previousOrigin;
    private Angle _previousRotation;

    public event Action<string>? AddPoint;
    public event Action<int>? RemovePoint;

    public GpsWaypointsControl()
    {
        IoCManager.InjectDependencies(this);
        Orientation = LayoutOrientation.Vertical;
        var input = new BoxContainer();
        input.AddChild(_name);
        input.AddChild(_save);
        AddChild(input);
        AddChild(_rows);
        _name.OnTextEntered += _ => Save();
        _save.OnPressed += _ => Save();
    }

    private void Save()
    {
        if (!_save.Disabled)
            AddPoint?.Invoke(_name.Text);
    }

    public void Populate(GpsWaypointsMessage state)
    {
        if (state.Points.Length > _indicators.Count)
            _name.Clear();

        _save.Disabled = state.Points.Length >= GpsWaypointsMessage.MaxPoints;
        _name.Editable = !_save.Disabled;
        _rows.DisposeAllChildren();
        _indicators.Clear();
        _refreshIn = 0;
        _previousOrigin = null;
        foreach (var point in state.Points)
        {
            var row = new BoxContainer();
            var arrow = new DirectionIcon(snap: false, minDistance: 0.5f) { SetSize = new(20, 20) };
            var range = new Label { MinWidth = 72 };
            var remove = new Button { Text = "×", ToolTip = Loc.GetString("pirate-gps-waypoint-remove") };
            remove.OnPressed += _ => RemovePoint?.Invoke(point.Id);
            row.AddChild(new Label { Text = point.Name, HorizontalExpand = true, ClipText = true, ToolTip = point.Name });
            row.AddChild(new Label { Text = $"{point.Coordinates.X:F0}, {point.Coordinates.Y:F0}", Margin = new Thickness(4, 0) });
            row.AddChild(arrow);
            row.AddChild(range);
            row.AddChild(remove);
            _rows.AddChild(row);
            _indicators.Add((point.Coordinates, arrow, range));
        }
    }

    public void UpdatePosition(MapCoordinates origin, float frameTime)
    {
        if (!VisibleInTree || _indicators.Count == 0)
            return;

        _refreshIn -= frameTime;
        if (_refreshIn > 0)
            return;

        _refreshIn = 0.1f;
        var rotation = _eye.CurrentEye.Rotation;
        if (_previousOrigin is { } previous && previous.Equals(origin) && rotation.Equals(_previousRotation))
            return;

        _previousOrigin = origin;
        _previousRotation = rotation;
        foreach (var (point, arrow, range) in _indicators)
        {
            arrow.Visible = point.MapId == origin.MapId;
            if (!arrow.Visible)
            {
                range.Text = Loc.GetString("pirate-gps-waypoint-off-map");
                continue;
            }

            var delta = point.Position - origin.Position;
            arrow.UpdateDirection(delta, -rotation);
            range.Text = Loc.GetString("pirate-gps-waypoint-range", ("distance", (int) MathF.Round(delta.Length())));
        }
    }
}
